import type { ReactElement } from 'react';
import { Alert } from 'react-native';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createGuardianClient, unwrap } from '@homebell/api-client';
import { createMockEnvironment, DEMO } from '@homebell/mocks/native';
import { redirectSystemPath } from '@/app/+native-intent';
import EnterCode from '@/app/enter-code';
import SignInScreen from '@/app/sign-in';
import WaitingScreen from '@/app/waiting';
import Welcome from '@/app/(auth)/welcome';
import MoveScreen from '@/app/(app)/move';
import ManagedGuardianScreen from '@/app/(app)/family/[guardianId]';
import InviteCodeScreen from '@/app/invite/[code]';
import { flow } from '@/features/flow-store';
import {
  clearCodeEntry,
  getCodeEntry,
  parseSignInLink,
  parseTypedCode,
  setCodeEntry,
} from '@/features/sign-in-code';

const METRICS = {
  frame: { x: 0, y: 0, width: 390, height: 844 },
  insets: { top: 0, right: 0, bottom: 0, left: 0 },
};
const mockParams: { current: Record<string, string> } = { current: {} };
const mockRouter = {
  canGoBack: () => true,
  back: jest.fn(),
  push: jest.fn(),
  replace: jest.fn(),
};
jest.mock('expo-router', () => ({
  get router() {
    return mockRouter;
  },
  useLocalSearchParams: () => mockParams.current,
  Redirect: () => null,
}));
const mockServices: { current: unknown } = { current: null };
const mockSession: { current: Record<string, unknown> } = { current: {} };
jest.mock('@/services/session', () => ({
  useServices: () => mockServices.current,
  useSession: () => mockSession.current,
  queryClient: { invalidateQueries: jest.fn() },
}));

const device = { platform: 'android', model: 'Pixel', osVersion: '16', appVersion: '1' } as const;
const NEW = '7b0e2f7c-9999-4222-8333-444455556666';
const OLD = '7b0e2f7c-8888-4222-8333-444455556666';

function setup(school = true) {
  const env = createMockEnvironment({
    app: 'guardian',
    simulator: false,
  });
  if (school) env.setScenario('school_codes');
  const clientFor = (deviceId: string) => {
    const t: { current: string | null } = { current: null };
    const client = createGuardianClient({
      baseUrl: 'https://api.homebell.app',
      fetch: env.fetch,
      getAccessToken: () => t.current,
      getDeviceId: () => deviceId,
    });
    return { client, t };
  };
  const store = new Map<string, string>();
  const me = clientFor(NEW);
  const signIn = jest.fn(async (x: { accessToken: string }) => void (me.t.current = x.accessToken));
  mockServices.current = {
    client: me.client,
    device: { getDeviceInfo: async () => device },
    secureStore: {
      get: async (k: string) => store.get(k) ?? null,
      set: async (k: string, v: string) => void store.set(k, v),
      delete: async (k: string) => void store.delete(k),
    },
  };
  mockSession.current = {
    status: 'signedOut',
    limited: false,
    signIn,
    signOut: jest.fn(),
    refreshMe: jest.fn(async () => undefined),
    signOutReason: null,
  };
  return { env, clientFor, store, me, signIn };
}

const show = (el: ReactElement) =>
  render(
    <SafeAreaProvider initialMetrics={METRICS}>
      <QueryClientProvider
        client={
          new QueryClient({
            defaultOptions: {
              queries: { gcTime: Infinity, retry: false },
              mutations: { gcTime: Infinity },
            },
          })
        }
      >
        {el}
      </QueryClientProvider>
    </SafeAreaProvider>,
  );

const open = async (proof: 'qr' | 'number' | 'code', secret: string) => {
  mockParams.current = { n: String(setCodeEntry({ proof, secret }).id) };
  await show(<SignInScreen />);
};

/** Signs in with the old phone, so this account has one. */
async function oldPhone(s: ReturnType<typeof setup>, qr: string) {
  const old = s.clientFor(OLD);
  const r = await unwrap(
    old.client.POST('/v1/auth/sign-in-codes/redeem', {
      body: { proof: 'qr', secret: qr, device },
    }),
  );
  if (r.outcome !== 'authenticated') throw new Error(r.outcome);
  old.t.current = r.tokens.accessToken;
  return { ...old, userTokens: r.tokens };
}

beforeEach(() => {
  clearCodeEntry();
  flow.conflict = null;
  jest.clearAllMocks();
});

describe('links and typed codes', () => {
  it('accepts only the verified https link', () => {
    expect(parseSignInLink('https://homebell.app/sign-in#q=qr_abcdefgh')).toEqual({
      proof: 'qr',
      secret: 'qr_abcdefgh',
    });
    expect(parseSignInLink('https://homebell.app/sign-in#c=ABCDEFGHJK')?.proof).toBe('code');
    for (const bad of [
      'homebell://sign-in#q=qr_abcdefgh',
      'http://homebell.app/sign-in#q=qr_abcdefgh',
      'https://homebell.app.evil.com/sign-in#q=qr_abcdefgh',
      'https://evil.com/https://homebell.app/sign-in#q=qr_abcdefgh',
      'https://homebell.app/sign-in?q=qr_abcdefgh',
    ])
      expect(parseSignInLink(bad)).toBeNull();
  });

  it('accepts the UAT link host only where it is configured', () => {
    const uat = 'links.staging.example.com';
    expect(parseSignInLink(`https://${uat}/sign-in#c=ABCDEFGHJK`, uat)).toEqual({
      proof: 'code',
      secret: 'ABCDEFGHJK',
    });
    expect(parseSignInLink(`https://${uat}/sign-in#c=ABCDEFGHJK`)).toBeNull(); // the real app's host is homebell.app
    expect(parseSignInLink('https://homebell.app/sign-in#c=ABCDEFGHJK', uat)).toBeNull();
    for (const bad of [
      'https://linksXstaging.example.com/sign-in#c=ABCDEFGHJK', // the dot is not a wildcard
      `https://${uat}.evil.com/sign-in#c=ABCDEFGHJK`,
      `http://${uat}/sign-in#c=ABCDEFGHJK`,
    ])
      expect(parseSignInLink(bad, uat)).toBeNull();
  });

  it('never routes a sign-in link, whatever its host or scheme', () => {
    for (const path of [
      'https://links.staging.example.com/sign-in#c=BAD',
      'homebell-uat://sign-in#q=qr_x2345678',
      'https://homebell.app/sign-in',
    ])
      expect(redirectSystemPath({ path, initial: false })).toBe('/');
  });

  it('keeps the secret out of the route', () => {
    const path = redirectSystemPath({
      path: 'https://homebell.app/sign-in#q=qr_abcdefgh',
      initial: true,
    });
    expect(path).toMatch(/^\/sign-in\?n=\d+$/);
    expect(getCodeEntry()?.secret).toBe('qr_abcdefgh');
    expect(redirectSystemPath({ path: 'homebell://sign-in#q=qr_x2345678', initial: false })).toBe(
      '/',
    );
    expect(redirectSystemPath({ path: 'homebell:///sign-in?q=1', initial: false })).toBe('/');
    expect(redirectSystemPath({ path: '/invite/GRNFD7K2QX', initial: false })).toBe(
      '/invite/GRNFD7K2QX',
    );
  });

  it('reads numbers and codes as people type them', () => {
    expect(parseTypedCode('1234 5678')).toEqual({ proof: 'number', secret: '12345678' });
    expect(parseTypedCode('abcde-fghjk')).toEqual({ proof: 'code', secret: 'ABCDEFGHJK' });
    expect(parseTypedCode('OIL23-45678')).toEqual({ proof: 'code', secret: '0112345678' });
    expect(parseTypedCode('١١١١ ٢٢٢٢')).toEqual({ proof: 'number', secret: '11112222' }); // Arabic keyboard
    expect(parseTypedCode('௧௨௩௪௫௬௭௮')).toEqual({ proof: 'number', secret: '12345678' }); // Tamil
    expect(parseTypedCode('1234567')).toBeNull();
    expect(parseTypedCode('ABCDEFGHJU')).toBeNull();
  });
});

describe('first screen', () => {
  it('asks for a code where the school signs people in', async () => {
    const s = setup();
    s.store.set('hb.claimToken', 'x');
    await show(<Welcome />);
    // First render in this file: slow on a busy machine (several test runs at once).
    await waitFor(() => screen.getByTestId('have-code'), { timeout: 5000 });
    await waitFor(() => screen.getByTestId('resume-claim'));
    expect(screen.queryByTestId('phone-input')).toBeNull();
    await fireEvent.press(screen.getByTestId('have-code'));
    expect(mockRouter.push).toHaveBeenCalledWith('/enter-code');
  });

  it('stays the same with SMS codes', async () => {
    setup(false);
    await show(<Welcome />);
    await waitFor(() => screen.getByTestId('phone-input'));
    expect(screen.queryByTestId('have-code')).toBeNull();
  });

  it('offers a retry when the method is not known', async () => {
    setup();
    let calls = 0;
    const { client } = mockServices.current as { client: Record<string, unknown> };
    (mockServices.current as { client: unknown }).client = {
      ...client,
      GET: async () => {
        calls++;
        throw new TypeError('offline');
      },
    };
    await show(<Welcome />);
    await waitFor(() => screen.getByText('Try again'));
    expect(screen.queryByTestId('phone-input')).toBeNull();
    expect(calls).toBeGreaterThan(0);
  });
});

describe('signing in with a school code', () => {
  it('typed number: mobile number, school name, Confirm', async () => {
    const s = setup();
    await show(<EnterCode />);
    await fireEvent.changeText(screen.getByTestId('code-input'), '1111 2222');
    await fireEvent.press(screen.getByTestId('code-continue'));
    expect(getCodeEntry()).toMatchObject({ proof: 'number', secret: DEMO.signInNumber });
    await screen.unmount();

    await open('number', DEMO.signInNumber);
    await fireEvent.changeText(screen.getByTestId('phone-input'), DEMO.phones.pending);
    await fireEvent.press(screen.getByTestId('check-code'));
    await waitFor(() => screen.getByTestId('confirm-code'));
    expect(s.signIn).not.toHaveBeenCalled(); // nothing is used before Confirm
    expect(s.env.db.state.signInCodes?.[0]?.state).toBe('open');
    await fireEvent.press(screen.getByTestId('confirm-code'));
    await waitFor(() => expect(s.signIn).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(mockRouter.replace).toHaveBeenCalledWith('/'));
    expect(getCodeEntry()).toBeNull();
  });

  it('scanned link: no phone needed, and a used code is refused', async () => {
    const s = setup();
    await open('qr', DEMO.signInQr);
    await waitFor(() => screen.getByTestId('confirm-code'));
    expect(screen.queryByTestId('phone-input')).toBeNull();
    await fireEvent.press(screen.getByTestId('confirm-code'));
    await waitFor(() => expect(s.signIn).toHaveBeenCalledTimes(1));
    await screen.unmount();

    await open('qr', DEMO.signInQr);
    await waitFor(() => screen.getByTestId('try-other-code'));
    expect(screen.queryByTestId('confirm-code')).toBeNull();
  });

  it('does not use a code that another app put in the route', async () => {
    setup();
    mockParams.current = { n: '999' };
    await show(<SignInScreen />);
    expect(screen.getByText('No code')).toBeTruthy();
  });

  it('adds the code to the account when already signed in', async () => {
    const s = setup();
    const old = await oldPhone(s, DEMO.signInQr);
    const add = jest.fn();
    s.me.t.current = old.userTokens.accessToken;
    (mockServices.current as { client: unknown }).client = {
      ...old.client,
      POST: (path: string, init: unknown) => {
        add(path);
        return (old.client.POST as unknown as (p: string, i: unknown) => unknown)(path, init);
      },
    };
    mockSession.current = { ...mockSession.current, status: 'signedIn' };
    await open('number', DEMO.signInNumber);
    await fireEvent.press(screen.getByTestId('confirm-code'));
    await waitFor(() => screen.getByTestId('try-other-code')); // that one is used
    expect(add.mock.calls).toEqual([['/v1/me/sign-in-codes/redeem']]);
    await screen.unmount();

    // A new code from the school for the same guardian: added, account refreshed, home.
    const db = s.env.db;
    const used = db.state.signInCodes!.find((c) => c.qr === DEMO.signInQr)!;
    db.state.signInCodes!.unshift({ ...used, id: db.id(), qr: 'qr_second_code', state: 'open' });
    await open('qr', 'qr_second_code');
    await waitFor(() => screen.getByText('Greenfield Academy'));
    await fireEvent.press(screen.getByTestId('confirm-code'));
    await waitFor(() => expect(mockRouter.replace).toHaveBeenCalledWith('/home'));
    expect(mockSession.current.refreshMe).toHaveBeenCalled();
    expect(db.state.signInCodes![0]!.state).toBe('used');
  });
});

describe('moving to a new phone', () => {
  it('the old phone shows a QR; the new phone confirms and gets the move screen', async () => {
    const s = setup();
    const old = await oldPhone(s, DEMO.signInQr);
    const onNew = mockServices.current;
    mockServices.current = { ...(onNew as object), client: old.client };
    await show(<MoveScreen />);
    await fireEvent.press(screen.getByTestId('show-move-code'));
    await waitFor(() => screen.getByLabelText('QR code for your new phone'));
    await screen.unmount();

    const record = s.env.db.state.signInCodes!.find((c) => c.kind === 'move')!;
    mockServices.current = onNew;
    await open('qr', record.qr!);
    await waitFor(() => screen.getByText('Use your account on this phone'));
    await fireEvent.press(screen.getByTestId('confirm-code'));
    await waitFor(() => expect(mockRouter.replace).toHaveBeenCalledWith('/device-conflict'));
    expect(flow.conflict).not.toBeNull();
    expect(s.signIn).not.toHaveBeenCalled();
  });
});

describe('invitation', () => {
  const claim = async (s: ReturnType<typeof setup>) => {
    mockParams.current = { code: DEMO.invitationCode };
    await show(<InviteCodeScreen />);
    await waitFor(() => screen.getByTestId('invite-phone'));
    expect(screen.queryByText('Send code to this number')).toBeNull();
    await fireEvent.changeText(screen.getByTestId('invite-phone'), DEMO.phones.invited);
    await fireEvent.press(screen.getByTestId('invite-send-code'));
    await waitFor(() => expect(s.store.get('hb.claimToken')).toBeTruthy());
    expect(mockRouter.replace).toHaveBeenCalledWith('/waiting');
    await screen.unmount();
    return s.env.db.state.invitations.find((i) => i.code === DEMO.invitationCode)!;
  };

  it('waits, and signs in once approved', async () => {
    const s = setup();
    const inv = await claim(s);
    expect(inv.state).toBe('awaiting_approval');
    const view = await show(<WaitingScreen />);
    await waitFor(() => screen.getByText('Waiting for approval'));
    await view.unmount();
    expect(s.signIn).not.toHaveBeenCalled();

    inv.state = 'redeemed';
    const g = s.env.db.state.guardians.find((x) => x.id === inv.guardianId)!;
    g.state = 'active';
    await show(<WaitingScreen />); // after an app restart: the token was kept
    await waitFor(() => expect(s.signIn).toHaveBeenCalledTimes(1));
    expect(s.store.has('hb.claimToken')).toBe(false);
  });

  it('a refused claim is over and its token is removed', async () => {
    const s = setup();
    const inv = await claim(s);
    inv.state = 'revoked';
    await show(<WaitingScreen />);
    await waitFor(() => screen.getByTestId('claim-over'));
    expect(s.store.has('hb.claimToken')).toBe(false);
  });

  it('a wrong number is refused; stopping the wait asks first and forgets the claim', async () => {
    const s = setup();
    mockParams.current = { code: DEMO.invitationCode };
    await show(<InviteCodeScreen />);
    await waitFor(() => screen.getByTestId('invite-phone'));
    await fireEvent.changeText(screen.getByTestId('invite-phone'), '+15550100099');
    await fireEvent.press(screen.getByTestId('invite-send-code'));
    await waitFor(() => screen.getByText("That number doesn't match the invitation."));
    expect(s.store.has('hb.claimToken')).toBe(false);
    await screen.unmount();

    await claim(s);
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    await show(<WaitingScreen />);
    await waitFor(() => screen.getByText('Stop waiting'));
    await fireEvent.press(screen.getByText('Stop waiting'));
    expect(s.store.has('hb.claimToken')).toBe(true); // asks first
    alert.mock.calls[0]![2]!.find((b) => b.text === 'Stop')!.onPress!();
    await waitFor(() => expect(mockRouter.replace).toHaveBeenCalledWith('/welcome'));
    expect(s.store.has('hb.claimToken')).toBe(false);
    alert.mockRestore();
  });

  it('the primary guardian sees the phone and approves it', async () => {
    const s = setup();
    const inv = await claim(s);
    const db = s.env.db;
    const inviter = db.state.guardians.find((g) => g.phone === DEMO.phones.primary)!;
    const code = db.state.signInCodes![0]!;
    // Signs the inviter in (a move code, because they use two schools).
    db.state.signInCodes!.unshift({
      ...code,
      id: db.id(),
      kind: 'move',
      tenantId: null,
      guardianId: null,
      userId: inviter.userId,
      qr: 'qr_inviter_code',
      state: 'open',
    });
    const inviterDevice = db.state.devices.find(
      (d) => d.userId === inviter.userId && d.state === 'active',
    );
    const phone = s.clientFor(inviterDevice?.id ?? OLD);
    const r = await unwrap(
      phone.client.POST('/v1/auth/sign-in-codes/redeem', {
        body: { proof: 'qr', secret: 'qr_inviter_code', device },
      }),
    );
    if (r.outcome !== 'authenticated') throw new Error(r.outcome);
    phone.t.current = r.tokens.accessToken;
    mockServices.current = { ...(mockServices.current as object), client: phone.client };
    mockParams.current = { guardianId: inv.guardianId };
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    await show(<ManagedGuardianScreen />);
    await waitFor(() => screen.getByTestId('phone-approval'));
    expect(screen.queryByText('Send a new code')).toBeNull();
    await fireEvent.press(screen.getByTestId('approve-phone'));
    expect(inv.state).toBe('awaiting_approval'); // asks first
    const buttons = alert.mock.calls[0]![2]!;
    buttons.find((b) => b.text === 'Approve')!.onPress!();
    await waitFor(() => expect(inv.state).toBe('redeemed'));
    await waitFor(() => expect(screen.queryByTestId('phone-approval')).toBeNull());
  });
});
