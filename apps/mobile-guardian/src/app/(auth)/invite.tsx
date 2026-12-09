import { router } from 'expo-router';
import { useState } from 'react';
import { t, toAsciiDigits } from '@homebell/copy';
import { Button, Field, Screen, Text } from '@/ui/components';

export default function EnterInviteCode() {
  const [code, setCode] = useState('');
  const clean = toAsciiDigits(code)
    .toUpperCase()
    .replace(/[^0-9A-Z]/g, '');
  return (
    <Screen
      testID="invite-code-screen"
      footer={
        <Button
          testID="lookup-invite"
          title={t('common.continue')}
          disabled={clean.length !== 10}
          onPress={() => router.push({ pathname: '/invite/[code]', params: { code: clean } })}
        />
      }
    >
      <Text variant="title">{t('app.invite.title')}</Text>
      <Text variant="muted">{t('app.invite.intro')}</Text>
      <Field
        testID="invite-code-input"
        label={t('app.invite.codeLabel')}
        value={code}
        onChangeText={setCode}
        autoCapitalize="characters"
        autoCorrect={false}
        maxLength={12}
        placeholder="GRNFD-7K2QX"
        style={{ fontSize: 22, letterSpacing: 4 }}
      />
    </Screen>
  );
}
