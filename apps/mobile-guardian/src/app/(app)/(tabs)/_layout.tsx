import { Tabs } from 'expo-router/js-tabs';
import type { ColorValue } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { keys } from '@/services/api';
import { useServices } from '@/services/session';
import { fontFamily } from '@/ui/font-family';
import { Icon, type IconName } from '@/ui/icons';
import { useTheme } from '@/ui/theme';
import { t } from '@homebell/copy';

const icon =
  (name: IconName) =>
  ({ color }: { color: ColorValue }) => <Icon name={name} color={color} />;

export default function TabsLayout() {
  const { c } = useTheme();
  const { client } = useServices();
  const { bottom } = useSafeAreaInsets();
  const notifications = useQuery({
    queryKey: keys.notifications,
    queryFn: () => unwrap(client.GET('/v1/me/notifications', { params: { query: { limit: 50 } } })),
  });
  const unread = notifications.data?.unreadCount ?? 0;
  const pad = Math.max(bottom, 10);
  return (
    <Tabs
      screenOptions={{
        headerShown: false,
        tabBarHideOnKeyboard: true,
        tabBarStyle: {
          backgroundColor: c.surface,
          borderTopColor: c.border,
          borderTopWidth: 1,
          elevation: 0,
          height: 60 + pad,
          paddingTop: 6,
          paddingBottom: pad,
        },
        tabBarActiveTintColor: c.primary,
        tabBarInactiveTintColor: c.textMuted,
        tabBarLabelStyle: { fontSize: 11, fontFamily: fontFamily('600') },
      }}
    >
      <Tabs.Screen name="home" options={{ title: t('app.tabs.home'), tabBarIcon: icon('home') }} />
      <Tabs.Screen
        name="history"
        options={{ title: t('app.tabs.history'), tabBarIcon: icon('clock') }}
      />
      <Tabs.Screen
        name="alerts"
        options={{
          title: unread ? t('app.tabs.inboxUnread', { count: unread }) : t('app.tabs.inbox'),
          tabBarIcon: icon('bell'),
        }}
      />
      <Tabs.Screen
        name="account"
        options={{ title: t('app.tabs.account'), tabBarIcon: icon('user') }}
      />
    </Tabs>
  );
}
