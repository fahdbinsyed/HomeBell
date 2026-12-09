import { Redirect } from 'expo-router';
import { useSession } from '@/services/session';
import { LoadingView } from '@/ui/components';
import { t } from '@homebell/copy';

export default function Index() {
  const { status, me, limited } = useSession();
  if (status === 'loading') return <LoadingView label={t('app.welcome.starting')} />;
  if (status === 'signedOut') return <Redirect href="/welcome" />;
  if (limited) return <Redirect href="/family/add" />;
  if (me?.termsAcceptanceRequired) return <Redirect href="/terms" />;
  return <Redirect href="/home" />;
}
