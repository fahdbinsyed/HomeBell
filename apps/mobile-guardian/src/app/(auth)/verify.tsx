import { router } from 'expo-router';
import { useEffect, useState } from 'react';
import { View } from 'react-native';
import { useMutation } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { codeOf, messageFor, metaOf } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { flow } from '@/features/flow-store';
import { Banner, Button, Logo, OtpField, Screen, Text } from '@/ui/components';
import { useTheme } from '@/ui/theme';
import { t } from '@homebell/copy';

export default function VerifyScreen() {
  const { client, device } = useServices();
  const { signIn } = useSession();
  const { c } = useTheme();
  const [code, setCode] = useState('');
  const [challenge, setChallenge] = useState(flow.challenge);
  const [now, setNow] = useState(Date.now());
  useEffect(() => {
    const h = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(h);
  }, []);
  // The code is passed to mutate() explicitly: auto-submit fires in the same tick as the last
  // keystroke, before React re-renders, so reading `code` from the closure would send 5 digits.
  const verify = useMutation({
    mutationFn: async (value: string) =>
      unwrap(
        client.POST('/v1/auth/otp/verify', {
          body: {
            challengeId: challenge!.challengeId,
            code: value,
            device: await device.getDeviceInfo(),
          },
        }),
      ),
    onSuccess: async (r) => {
      if (r.outcome === 'authenticated') {
        flow.phone = '';
        await signIn(r.tokens, r.me);
        router.replace('/');
      } else if (r.outcome === 'device_conflict') {
        flow.conflict = r.conflict;
        router.replace('/device-conflict');
      } else router.replace('/no-account');
    },
    onError: () => setCode(''),
  });
  const resend = useMutation({
    mutationFn: () =>
      unwrap(client.POST('/v1/auth/otp/resend', { body: { challengeId: challenge!.challengeId } })),
    onSuccess: (next) => {
      // A fresh code was sent: drop the old "wrong code" error and attempts count.
      verify.reset();
      setCode('');
      setChallenge(next);
    },
  });
  if (!challenge)
    return (
      <Screen>
        <Banner tone="warning" message={t('app.verify.startAgain')} />
        <Button title={t('common.back')} onPress={() => router.replace('/welcome')} />
      </Screen>
    );
  const wait = Math.max(0, Math.ceil((Date.parse(challenge.resendAvailableAt) - now) / 1000));
  const err = verify.error ?? resend.error;
  const remaining =
    codeOf(verify.error) === 'OTP_INVALID' ? metaOf(verify.error).remainingAttempts : undefined;
  const dead = ['OTP_EXPIRED', 'OTP_ATTEMPTS_EXCEEDED', 'OTP_CHALLENGE_NOT_FOUND'].includes(
    codeOf(verify.error) ?? '',
  );
  return (
    <Screen testID="verify-screen" surface contentStyle={{ paddingHorizontal: 24, gap: 18 }}>
      <View style={{ alignItems: 'center', gap: 10, paddingTop: 36 }}>
        <Logo />
        <Text accessibilityRole="header" style={{ fontSize: 26, fontWeight: '800' }}>
          HomeBell
        </Text>
        <Text variant="muted" style={{ fontSize: 15, textAlign: 'center' }}>
          {t('app.welcome.tagline')}
        </Text>
      </View>
      <View style={{ gap: 8 }}>
        <Text style={{ fontSize: 13, fontWeight: '700', color: c.tones.success.fg }}>
          {t('app.verify.sent', { phone: challenge.maskedPhone })}
        </Text>
        <OtpField
          testID="otp-input"
          value={code}
          onChange={(v) => {
            setCode(v);
            if (v.length === 6 && !verify.isPending) verify.mutate(v);
          }}
        />
      </View>
      {err && (
        <Banner
          tone="danger"
          message={`${messageFor(err)}${typeof remaining === 'number' ? ` ${t('app.verify.attemptsLeft', { count: remaining })}` : ''}`}
        />
      )}
      <Button
        testID="verify-code"
        title={t('app.verify.verify')}
        loading={verify.isPending}
        disabled={code.length !== 6 || dead}
        onPress={() => verify.mutate(code)}
      />
      <View>
        <Button
          testID="resend-code"
          title={wait > 0 ? t('app.verify.resendIn', { seconds: wait }) : t('app.verify.resend')}
          variant="ghost"
          disabled={wait > 0}
          loading={resend.isPending}
          onPress={() => resend.mutate()}
        />
        <Button
          title={dead ? t('app.verify.requestNew') : t('app.verify.changeNumber')}
          variant="ghost"
          onPress={() => router.replace('/welcome')}
        />
      </View>
      <View style={{ flex: 1 }} />
      <Text variant="small" style={{ textAlign: 'center' }}>
        {t('app.verify.sendsLeft', { count: challenge.remainingSends })}
      </Text>
    </Screen>
  );
}
