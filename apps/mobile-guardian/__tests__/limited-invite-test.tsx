import { SafeAreaProvider } from 'react-native-safe-area-context';
import { fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createGuardianClient, unwrap } from '@homebell/api-client';
import { createMockEnvironment, DEMO } from '@homebell/mocks/native';
import AddGuardianScreen from '@/app/(app)/family/add';

const METRICS = {
  frame: { x: 0, y: 0, width: 390, height: 844 },
  insets: { top: 0, right: 0, bottom: 0, left: 0 },
};
jest.mock('expo-router', () => ({
  router: { canGoBack: () => true, back: jest.fn(), replace: jest.fn() },
}));
const mockServices: { current: unknown } = { current: null };
jest.mock('@/services/session', () => ({
  useServices: () => mockServices.current,
  useSession: () => ({ limited: true, signOut: jest.fn() }),
}));

it('lets a purchase-only session buy a license and choose the children', async () => {
  const env = createMockEnvironment({ app: 'guardian', simulator: false });
  let token: string | null = null;
  const bought: string[] = [];
  const deviceId = '7b0e2f7c-9999-4222-8333-444455556666';
  const client = createGuardianClient({
    baseUrl: 'https://api.homebell.app',
    fetch: env.fetch,
    getAccessToken: () => token,
    getDeviceId: () => deviceId,
  });
  mockServices.current = {
    client,
    billing: {
      provider: 'google_play',
      purchase: async (i: { tenantId?: string }) => {
        bought.push(i.tenantId ?? 'x');
        return { status: 'cancelled' };
      },
    },
  };
  const ch = await unwrap(
    client.POST('/v1/auth/otp/send', {
      body: { phone: DEMO.phones.conflictInCooldown, purpose: 'login' },
    }),
  );
  const v = await unwrap(
    client.POST('/v1/auth/otp/verify', {
      body: {
        challengeId: ch.challengeId,
        code: DEMO.otpCode,
        device: { platform: 'android', model: 'Pixel', osVersion: '16', appVersion: '1.0.0' },
      },
    }),
  );
  if (v.outcome !== 'device_conflict') throw new Error(v.outcome);
  const t = await unwrap(
    client.POST('/v1/auth/device-conflict/limited-session', {
      body: { conflictToken: v.conflict.conflictToken },
    }),
  );
  token = t.accessToken;

  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { gcTime: Infinity, retry: false },
      mutations: { gcTime: Infinity },
    },
  });
  await render(
    <SafeAreaProvider initialMetrics={METRICS}>
      <QueryClientProvider client={queryClient}>
        <AddGuardianScreen />
      </QueryClientProvider>
    </SafeAreaProvider>,
  );
  await waitFor(() =>
    expect(screen.getAllByLabelText(/^Allow pickup of /).length).toBeGreaterThan(0),
  );
  fireEvent.press(screen.getByTestId('buy-seat'));
  await waitFor(() => expect(bought).toHaveLength(1));
});
