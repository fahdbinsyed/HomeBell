import { router } from 'expo-router';
import { useMutation } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { messageFor } from '@/services/api';
import { useServices, useSession } from '@/services/session';
import { useSignOutWithWarning } from '@/features/sign-in-code';
import { Banner, Button, Card, Screen, Text } from '@/ui/components';
import { t } from '@homebell/copy';

export default function TermsScreen() {
  const { client } = useServices();
  const { me, refreshMe } = useSession();
  const signOut = useSignOutWithWarning();
  const accept = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/me/terms-acceptance', {
          body: { termsVersion: me?.currentTermsVersion ?? '' },
        }),
      ),
    onSuccess: async () => {
      await refreshMe();
      router.replace('/home');
    },
  });
  return (
    <Screen
      testID="terms-screen"
      footer={
        <Button
          testID="accept-terms"
          title={t('app.terms.agree')}
          loading={accept.isPending}
          onPress={() => accept.mutate()}
        />
      }
    >
      <Text variant="title" accessibilityRole="header">
        {t('app.terms.title')}
      </Text>
      {accept.error && <Banner tone="danger" message={messageFor(accept.error)} />}
      <Card>
        <Text variant="label">{t('app.terms.howTitle')}</Text>
        <Text>{t('app.terms.how1')}</Text>
        <Text>{t('app.terms.how2')}</Text>
      </Card>
      <Card>
        <Text variant="label">{t('app.terms.dataTitle')}</Text>
        <Text>{t('app.terms.data')}</Text>
      </Card>
      <Button title={t('app.terms.notNow')} variant="ghost" onPress={() => signOut()} />
    </Screen>
  );
}
