import { router } from 'expo-router';
import { useState } from 'react';
import { t, toAsciiDigits } from '@homebell/copy';
import { Button, Field, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';

const normalise = (v: string) =>
  toAsciiDigits(v)
    .toUpperCase()
    .replace(/[^0-9A-Z]/g, '');

/** Manual entry for an invitation code (when the guardian did not open the invite link). */
export default function EnterInvitationCode() {
  const [code, setCode] = useState('');
  const valid = normalise(code).length === 10;
  return (
    <Screen
      testID="invite-code-screen"
      header={<Header title={t('app.invite.codeLabel')} />}
      footer={
        <Button
          testID="lookup-invite"
          title={t('common.continue')}
          disabled={!valid}
          onPress={() => router.push(`/invite/${normalise(code)}`)}
        />
      }
    >
      <Text variant="title">{t('app.invite.enterTitle')}</Text>
      <Text variant="muted">{t('app.invite.enterNote')}</Text>
      <Field
        testID="invite-code-input"
        label={t('app.invite.codeLabel')}
        value={code}
        onChangeText={(v) => setCode(v.toUpperCase().slice(0, 14))}
        autoCapitalize="characters"
        autoCorrect={false}
        autoFocus
        placeholder="GRNFD7K2QX"
      />
    </Screen>
  );
}
