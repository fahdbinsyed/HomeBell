import { router } from 'expo-router';
import { useState } from 'react';
import { parseTypedCode, setCodeEntry } from '@/features/sign-in-code';
import { Button, Field, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';
import { t } from '@homebell/copy';

/** The number shown at school, or the code of a link or letter. */
export default function EnterCode() {
  const [text, setText] = useState('');
  const code = parseTypedCode(text);
  return (
    <Screen
      testID="enter-code-screen"
      header={<Header title={t('app.code.title')} />}
      footer={
        <Button
          testID="code-continue"
          title={t('common.continue')}
          disabled={!code}
          onPress={() => {
            const { id } = setCodeEntry(code!);
            router.push({ pathname: '/sign-in', params: { n: String(id) } });
          }}
        />
      }
    >
      <Text variant="title">{t('app.code.typeTitle')}</Text>
      <Text style={{ fontSize: 17, lineHeight: 24 }}>{t('app.code.format')}</Text>
      <Field
        testID="code-input"
        label={t('app.code.label')}
        value={text}
        onChangeText={(v) => setText(v.slice(0, 20))}
        autoCapitalize="characters"
        autoCorrect={false}
        autoComplete="off"
        autoFocus
        style={{
          fontSize: 26,
          letterSpacing: 3,
          textAlign: 'left',
          // Codes and phone numbers read left to right in every language.
          writingDirection: 'ltr',
          minHeight: 60,
        }}
      />
    </Screen>
  );
}
