import { Alert } from 'react-native';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createGuardianClient, unwrap } from '@homebell/api-client';
import { createMockEnvironment, DEMO } from '@homebell/mocks/native';
import PickupStatusScreen from '@/app/(app)/pickup/[requestId]';

const METRICS = {
  frame: { x: 0, y: 0, width: 390, height: 844 },
  insets: { top: 0, right: 0, bottom: 0, left: 0 },
};
let mockRequestId = '';
jest.mock('expo-router', () => ({
  router: { canGoBack: () => true, back: jest.fn(), replace: jest.fn() },
  useLocalSearchParams: () => ({ requestId: mockRequestId }),
}));
const mockServices: { current: unknown } = { current: null };
jest.mock('@/services/session', () => ({ useServices: () => mockServices.current }));

it('shows the request and cancels it after confirmation', async () => {
  const env = createMockEnvironment({ app: 'guardian', simulator: false });
  env.setScenario('quiet_queue');
  let token: string | null = null;
  const deviceId = '7b0e2f7c-1111-4222-8333-444455556666';
  const client = createGuardianClient({
    baseUrl: 'https://api.homebell.app',
    fetch: env.fetch,
    getAccessToken: () => token,
    getDeviceId: () => deviceId,
  });
  mockServices.current = { client };
  const ch = await unwrap(
    client.POST('/v1/auth/otp/send', { body: { phone: DEMO.phones.primary, purpose: 'login' } }),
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
  if (v.outcome !== 'authenticated') throw new Error(v.outcome);
  token = v.tokens.accessToken;
  await client.POST('/v1/me/terms-acceptance', {
    body: { termsVersion: v.me.currentTermsVersion ?? '' },
  });
  const kids = await unwrap(client.GET('/v1/me/children'));
  const child = kids.items.find((k) => k.pickup.eligible && !k.activeRequest)!;
  const created = await unwrap(
    client.POST('/v1/me/pickup-requests', {
      params: { header: { 'Idempotency-Key': 'test-key-0001' } },
      body: { tenantId: child.tenantId, studentIds: [child.studentId] },
    }),
  );
  mockRequestId = created.created[0]!.id;

  const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
  const queryClient = new QueryClient({
    defaultOptions: { queries: { gcTime: Infinity }, mutations: { gcTime: Infinity } },
  });
  await render(
    <SafeAreaProvider initialMetrics={METRICS}>
      <QueryClientProvider client={queryClient}>
        <PickupStatusScreen />
      </QueryClientProvider>
    </SafeAreaProvider>,
  );
  await fireEvent.press(await screen.findByTestId('cancel-request', {}, { timeout: 8000 }));
  const buttons = alert.mock.calls[0]![2]!;
  expect(buttons.map((b) => b.text)).toEqual(['Keep request', 'Cancel request']);
  buttons[1]!.onPress!();
  await waitFor(() => expect(screen.queryByTestId('cancel-request')).toBeNull(), { timeout: 8000 });
  expect(screen.getAllByText('Cancelled').length).toBeGreaterThan(0);
  expect(screen.queryByTestId('confirm-picked-up')).toBeNull();
  screen.unmount();
  queryClient.clear();
  env.stop();
}, 30_000);
