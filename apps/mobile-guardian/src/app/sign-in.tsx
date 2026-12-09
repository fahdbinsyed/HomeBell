import { router, useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { codeOf, messageFor } from '@/services/api';
import { queryClient, useServices, useSession } from '@/services/session';
import { flow } from '@/features/flow-store';
import { defaultCountry, isValidPhone, toE164 } from '@/features/phone';
import { clearCodeEntry, getCodeEntry, type CodeEntry } from '@/features/sign-in-code';
import { Banner, Button, Card, LoadingView, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';
import { PhoneField } from '@/ui/phone-field';
import { t } from '@homebell/copy';

/**
 * A school code or move QR, from a link or typed (ADR-0021). Shows the school and waits for Confirm: opening a link
 * never uses the code. Signed in, the code is added to this account.
 */
export default function SignInScreen() {
  const { n } = useLocalSearchParams<{ n?: string }>();
  const { status, limited } = useSession();
  // Held here because the store is cleared as soon as the code is used. A second link only changes `n`.
  const live = getCodeEntry();
  const [held, setHeld] = useState(live);
  if (live && live.id !== held?.id) setHeld(live);
  const current = held && String(held.id) === n ? held : null;
  if (status === 'loading') return <LoadingView label={t('app.welcome.starting')} />;
  if (!current)
    return <Notice title={t('app.signIn.noCode')} message={t('app.signIn.noCodeNote')} />;
  if (status === 'signedIn' && limited)
    return <Notice title={t('app.signIn.finishFirst')} message={t('app.signIn.finishFirstNote')} />;
  // Just signed in or added with it: the next screen is on its way.
  if (status === 'signedIn' && live?.id !== current.id) return <LoadingView />;
  return status === 'signedIn' ? (
    <AddCode key={current.id} entry={current} />
  ) : (
    <UseCode key={current.id} entry={current} />
  );
}

const leave = () => {
  clearCodeEntry();
  router.replace('/');
};

function Notice({ title, message }: { title: string; message: string }) {
  return (
    <Screen header={<Header title={t('app.code.title')} onBack={leave} />}>
      <Banner tone="warning" title={title} message={message} />
      <Button title={t('common.back')} variant="secondary" onPress={leave} />
    </Screen>
  );
}

function Failed({ error }: { error: unknown }) {
  return (
    <>
      <Banner tone="danger" message={messageFor(error)} />
      {codeOf(error) === 'SIGN_IN_CODE_INVALID' && (
        <Button
          testID="try-other-code"
          title={t('app.signIn.typeAnother')}
          variant="secondary"
          onPress={() => {
            clearCodeEntry();
            router.replace('/enter-code');
          }}
        />
      )}
    </>
  );
}

/** Signed out: show the school, confirm, sign in. */
function UseCode({ entry }: { entry: CodeEntry }) {
  const { client, device } = useServices();
  const { signIn } = useSession();
  const byNumber = entry.proof === 'number';
  const [phone, setPhone] = useState('');
  const [country, setCountry] = useState(defaultCountry);
  // The number shown at school is looked up together with the mobile number.
  const [checked, setChecked] = useState<string | null>(null);
  const e164 = toE164(phone, country);
  const preview = useQuery({
    queryKey: ['sign-in-code', entry.id, checked],
    queryFn: () =>
      unwrap(
        client.POST('/v1/auth/sign-in-codes/preview', {
          body: {
            proof: entry.proof,
            secret: entry.secret,
            ...(checked ? { phone: checked } : {}),
          },
        }),
      ),
    enabled: !byNumber || !!checked,
    retry: false, // every try counts against the limit
    staleTime: Infinity,
    gcTime: 0,
  });
  const redeem = useMutation({
    mutationFn: async () => {
      const r = await unwrap(
        client.POST('/v1/auth/sign-in-codes/redeem', {
          body: {
            proof: entry.proof,
            secret: entry.secret,
            ...(preview.data!.phoneRequired ? { phone: checked ?? e164 } : {}),
            device: await device.getDeviceInfo(),
          },
        }),
      );
      clearCodeEntry();
      if (r.outcome === 'authenticated') {
        await signIn(r.tokens, r.me);
        router.replace('/');
      } else if (r.outcome === 'device_conflict') {
        flow.conflict = r.conflict;
        router.replace('/device-conflict');
      } else router.replace('/no-account');
    },
  });
  if (!byNumber && preview.isPending) return <LoadingView label={t('app.signIn.checking')} />;
  const p = preview.data;
  const move = p?.purpose === 'device_move';
  const askPhone = byNumber ? !p : !!p?.phoneRequired;
  const error = redeem.error ?? preview.error;
  return (
    <Screen
      testID="sign-in-code-screen"
      header={
        <Header title={move ? t('app.signIn.moveTitle') : t('app.signIn.title')} onBack={leave} />
      }
      footer={
        p ? (
          <Button
            testID="confirm-code"
            title={t('common.confirm')}
            loading={redeem.isPending}
            disabled={(askPhone && !isValidPhone(e164)) || redeem.isSuccess}
            onPress={() => redeem.mutate()}
          />
        ) : byNumber ? (
          <Button
            testID="check-code"
            title={t('common.continue')}
            loading={preview.isFetching}
            disabled={!isValidPhone(e164)}
            onPress={() => (checked === e164 ? void preview.refetch() : setChecked(e164))}
          />
        ) : undefined
      }
    >
      {p && (
        <Card>
          <Text variant="title">{move ? t('app.signIn.useHere') : p.tenantName}</Text>
          <Text style={{ fontSize: 17, lineHeight: 24 }}>
            {move ? t('app.signIn.moveNote') : t('app.signIn.schoolNote')}
          </Text>
        </Card>
      )}
      {askPhone && (
        <PhoneField
          testID="phone-input"
          label={t('app.signIn.yourNumber')}
          value={phone}
          onChange={setPhone}
          country={country}
          onCountry={setCountry}
          editable={!redeem.isPending && !preview.isFetching}
          hint={t('app.welcome.numberHint')}
        />
      )}
      {!!error && <Failed error={error} />}
      {!!preview.error && !byNumber && codeOf(preview.error) !== 'SIGN_IN_CODE_INVALID' && (
        <Button
          title={t('common.tryAgain')}
          variant="secondary"
          loading={preview.isFetching}
          onPress={() => void preview.refetch()}
        />
      )}
    </Screen>
  );
}

/** Signed in: add the school of this code. The server checks that it belongs to this account. */
function AddCode({ entry }: { entry: CodeEntry }) {
  const { client } = useServices();
  const { refreshMe } = useSession();
  // A number needs the mobile number to look it up; when adding, the server already knows it.
  const lookUp = entry.proof !== 'number';
  const preview = useQuery({
    queryKey: ['sign-in-code', entry.id, 'add'],
    queryFn: () =>
      unwrap(
        client.POST('/v1/auth/sign-in-codes/preview', {
          body: { proof: entry.proof, secret: entry.secret },
        }),
      ),
    enabled: lookUp,
    retry: false,
    staleTime: Infinity,
    gcTime: 0,
  });
  const add = useMutation({
    mutationFn: async () => {
      await unwrap(
        client.POST('/v1/me/sign-in-codes/redeem', {
          body: { proof: entry.proof, secret: entry.secret },
        }),
      );
      clearCodeEntry();
      // The code is used now: a failed refresh must not look like a failed code.
      await refreshMe().catch(() => undefined);
      void queryClient.invalidateQueries();
      router.replace('/home');
    },
  });
  if (lookUp && preview.isPending) return <LoadingView label={t('app.signIn.checking')} />;
  if (preview.data?.purpose === 'device_move')
    return <Notice title={t('app.signIn.useOnNew')} message={t('app.signIn.useOnNewNote')} />;
  const error = add.error ?? preview.error;
  return (
    <Screen
      testID="add-code-screen"
      header={<Header title={t('app.signIn.addTitle')} onBack={leave} />}
      footer={
        preview.error ? undefined : (
          <Button
            testID="confirm-code"
            title={t('common.confirm')}
            loading={add.isPending}
            disabled={add.isSuccess}
            onPress={() => add.mutate()}
          />
        )
      }
    >
      {!preview.error && (
        <Card>
          <Text variant="title">{preview.data?.tenantName ?? t('app.signIn.addThis')}</Text>
          <Text style={{ fontSize: 17, lineHeight: 24 }}>{t('app.signIn.addNote')}</Text>
        </Card>
      )}
      {!!error && <Failed error={error} />}
      {!!preview.error && codeOf(preview.error) !== 'SIGN_IN_CODE_INVALID' && (
        <Button
          title={t('common.tryAgain')}
          variant="secondary"
          loading={preview.isFetching}
          onPress={() => void preview.refetch()}
        />
      )}
    </Screen>
  );
}
