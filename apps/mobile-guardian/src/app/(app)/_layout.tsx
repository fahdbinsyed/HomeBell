import { Redirect, Stack } from 'expo-router';
import { useSession } from '@/services/session';
import { useTheme } from '@/ui/theme';

export default function AppLayout() {
  const { status, me, limited } = useSession();
  const { c } = useTheme();
  if (status === 'signedOut') return <Redirect href="/welcome" />;
  if (status === 'signedIn' && me?.termsAcceptanceRequired && !limited)
    return <Redirect href="/terms" />;
  return (
    <Stack
      screenOptions={{
        headerShown: false,
        contentStyle: { backgroundColor: c.bg },
      }}
    />
  );
}
