import { Redirect, router } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, AppState } from 'react-native';
import { useMutation, useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { codeOf, messageFor } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { flow } from '@/features/flow-store';
import { Banner, Button, LoadingView, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';
import { useTheme } from '@/ui/theme';
import { t } from '@homebell/copy';

/** The claim is over; its token is no use any more. */
const OVER = [
  'INVITATION_EXPIRED',
  'INVITATION_REVOKED',
  'INVITATION_ALREADY_USED',
  'INVITATION_ACCOUNT_EXISTS',
];

/**
 * An invited guardian waits here until the primary guardian (or the school) approves this phone. No session yet: the
 * token in secure storage can only ask for the state and, once approved, sign in.
 */
export default function WaitingScreen() {
  const { client, secureStore } = useServices();
  const { status, signIn } = useSession();
  const { c } = useTheme();
  const [token, setToken] = useState<string | null | undefined>(undefined);
  const [over, setOver] = useState<unknown>(null);
  const started = useRef(false);
  useEffect(() => {
    void secureStore.get('hb.claimToken').then(setToken);
  }, [secureStore]);
  const end = async (e: unknown) => {
    if (!OVER.includes(codeOf(e) ?? '')) return;
    setOver(e);
    await secureStore.delete('hb.claimToken');
  };
  const state = useQuery({
    queryKey: ['claim-status'],
    queryFn: async () => {
      try {
        return await unwrap(
          client.POST('/v1/invitations/claims/status', { body: { claimToken: token! } }),
        );
      } catch (e) {
        await end(e);
        throw e;
      }
    },
    enabled: !!token && !over && status === 'signedOut',
    // The limit is 6 a minute. Stops once approved.
    refetchInterval: (q) => (q.state.data?.state === 'approved' ? false : 15_000),
    retry: false,
    gcTime: 0,
    staleTime: 0,
  });
  const complete = useMutation({
    mutationFn: async () => {
      const r = await unwrap(
        client.POST('/v1/invitations/claims/complete', { body: { claimToken: token! } }),
      );
      await secureStore.delete('hb.claimToken');
      if (r.outcome === 'authenticated') {
        await signIn(r.tokens, r.me);
        router.replace('/');
      } else if (r.outcome === 'device_conflict') {
        flow.conflict = r.conflict;
        router.replace('/device-conflict');
      } else router.replace('/no-account');
    },
    onError: end,
  });
  const approved = state.data?.state === 'approved';
  const { mutate } = complete;
  useEffect(() => {
    if (!approved || started.current) return;
    started.current = true;
    mutate();
  }, [approved, mutate]);
  const { refetch } = state;
  useEffect(() => {
    const sub = AppState.addEventListener('change', (s) => {
      if (s === 'active' && token && !over && !started.current) void refetch();
    });
    return () => sub.remove();
  }, [refetch, token, over]);

  if (status === 'signedIn') return <Redirect href="/" />;
  if (token === undefined) return <LoadingView />;
  const home = () => router.replace('/welcome');
  if (!token || over)
    return (
      <Screen testID="claim-over" header={<Header title={t('app.waiting.header')} onBack={home} />}>
        <Banner tone="warning" message={over ? messageFor(over) : t('app.waiting.none')} />
        <Button title={t('app.waiting.backToStart')} onPress={home} />
      </Screen>
    );
  return (
    <Screen
      testID="waiting-screen"
      header={<Header title={t('app.waiting.header')} onBack={home} />}
    >
      <Text variant="title" accessibilityRole="header">
        {approved ? t('app.waiting.approved') : t('app.waiting.waiting')}
      </Text>
      <Text style={{ fontSize: 17, lineHeight: 24 }}>
        {approved ? t('app.waiting.signingIn') : t('app.waiting.askInviter')}
      </Text>
      {!complete.error && <ActivityIndicator size="large" color={c.primary} />}
      {complete.error ? (
        <>
          <Banner tone="danger" message={messageFor(complete.error)} />
          <Button
            title={t('common.tryAgain')}
            loading={complete.isPending}
            onPress={() => mutate()}
          />
        </>
      ) : state.error && codeOf(state.error) !== 'RATE_LIMITED' ? (
        <Banner tone="warning" message={messageFor(state.error)} />
      ) : null}
      {!approved && (
        <Button
          title={t('app.waiting.stop')}
          variant="ghost"
          onPress={() =>
            Alert.alert(t('app.waiting.stopQuestion'), t('app.waiting.stopNote'), [
              { text: t('app.waiting.keepWaiting'), style: 'cancel' },
              {
                text: t('app.waiting.stopButton'),
                style: 'destructive',
                onPress: () => void secureStore.delete('hb.claimToken').then(home),
              },
            ])
          }
        />
      )}
    </Screen>
  );
}
