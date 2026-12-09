import { router } from 'expo-router';
import { Button, Card, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';
import { flow } from '@/features/flow-store';
import { t } from '@homebell/copy';

export default function NoAccountScreen() {
  return (
    <Screen testID="no-account-screen" header={<Header title={t('app.noAccount.title')} />}>
      <Text variant="muted">
        {t('app.noAccount.notRegistered', { phone: flow.phone || t('app.noAccount.thisNumber') })}
      </Text>
      <Card>
        <Text variant="label">{t('app.noAccount.whatYouCanDo')}</Text>
        <Text>{t('app.noAccount.askOffice')}</Text>
        <Text>{t('app.noAccount.useInvite')}</Text>
      </Card>
      <Button title={t('app.welcome.invitationCode')} onPress={() => router.replace('/invite')} />
      <Button
        title={t('app.noAccount.tryAnother')}
        variant="secondary"
        onPress={() => router.replace('/welcome')}
      />
    </Screen>
  );
}
