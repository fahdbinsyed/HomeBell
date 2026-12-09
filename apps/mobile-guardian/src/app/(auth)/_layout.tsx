import { Redirect, Stack } from 'expo-router';
import { useSession } from '@/services/session';
import { useTheme } from '@/ui/theme';

export default function AuthLayout() {
  const { status } = useSession();
  const { c } = useTheme();
  if (status === 'signedIn') return <Redirect href="/" />;
  return (
    <Stack
      screenOptions={{
        headerShown: false,
        contentStyle: { backgroundColor: c.bg },
      }}
    />
  );
}
