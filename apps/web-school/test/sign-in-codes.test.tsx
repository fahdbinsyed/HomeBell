/** School sign-in codes in the portal, against the mock API (ADR-0021). */
import type { ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createHomeBellClient, type HomeBellClient } from '@homebell/api-client';
import { createTestEnvironment, DEMO } from '@homebell/mocks/node';
import { ToastProvider } from '@homebell/ui-web';

const state = vi.hoisted(() => ({
  client: null as unknown,
  can: (_p: string) => true as boolean,
  canWrite: true,
  made: [] as string[],
}));
vi.mock('@homebell/web-core', async (original) => ({
  ...(await original<object>()),
  useApi: () => ({ client: state.client }),
}));
vi.mock('@/lib/school', () => ({
  useSchool: () => ({
    tenantId: DEMO.greenfield,
    can: state.can,
    canWrite: state.canWrite,
    has: () => true,
    membership: { tenantName: 'Greenfield School' },
  }),
  schoolKey: (...x: unknown[]) => ['school', ...x],
}));
vi.mock('qrcode', () => ({
  default: {
    toDataURL: (url: string) => {
      state.made.push(url);
      return Promise.resolve('data:image/png;base64,');
    },
  },
}));

import LettersPage from '../src/app/t/[tenantId]/guardians/letters/page';
import { GuardianDetail } from '../src/components/guardian-detail';
import {
  canGetCode,
  chunks,
  letterGuardians,
  spellCode,
  spellNumber,
  timeLeft,
} from '../src/lib/sign-in-codes';

let env: ReturnType<typeof createTestEnvironment>;

async function start(scenario?: string) {
  env = createTestEnvironment('school', scenario);
  const client: HomeBellClient = createHomeBellClient({
    baseUrl: 'http://mock.local',
    fetch: env.fetch,
  });
  state.client = client;
  const admin = env.db.state.memberships.find(
    (m) => m.tenantId === DEMO.greenfield && m.role === 'school.admin' && m.status === 'active',
  )!;
  const email = env.db.state.users.find((u) => u.id === admin.userId)!.email!;
  const r = await client.POST('/v1/auth/staff/login', {
    body: { email, password: DEMO.password, audience: 'school' },
  });
  const body = r.data as { status: string; mfaToken?: string };
  if (body.status === 'mfa_required')
    await client.POST('/v1/auth/staff/mfa/verify', {
      body: { mfaToken: body.mfaToken!, code: DEMO.mfaCode },
    });
}

const show = (ui: ReactNode) =>
  render(
    <QueryClientProvider
      client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}
    >
      <ToastProvider>{ui}</ToastProvider>
    </QueryClientProvider>,
  );
const guardian = (phone: string) =>
  env.db.state.guardians.find((g) => g.phone === phone && g.tenantId === DEMO.greenfield)!;
const codesOf = (id: string) => env.db.state.signInCodes!.filter((c) => c.guardianId === id);
const button = (name: string | RegExp) => screen.findByRole('button', { name });

beforeEach(() => {
  state.can = () => true;
  state.canWrite = true;
  state.made = [];
});

describe('helpers', () => {
  it('spell codes, time and chunks', () => {
    expect(spellNumber('12345678')).toBe('1234 5678');
    expect(spellCode('ABCDEFGHJK')).toBe('ABCDE-FGHJK');
    expect([timeLeft(900_000), timeLeft(61_000), timeLeft(-5)]).toEqual(['15:00', '1:01', '0:00']);
    expect(chunks([1, 2, 3, 4, 5], 2)).toEqual([[1, 2], [3, 4], [5]]);
    expect(chunks([], 2)).toEqual([]);
  });
  it('who can get a code', () => {
    expect(canGetCode({ kind: 'primary', state: 'pending_activation' })).toBe(true);
    expect(canGetCode({ kind: 'additional', state: 'active' })).toBe(true);
    expect(canGetCode({ kind: 'additional', state: 'pending_activation' })).toBe(false);
    for (const s of ['blocked', 'deactivated', 'revoked'] as const)
      expect(canGetCode({ kind: 'primary', state: s })).toBe(false);
  });
  it('one letter per guardian, only those who need one', () => {
    const g = (guardianId: string, s: 'active' | 'pending_activation' | 'blocked') => ({
      primaryGuardian: { guardianId, fullName: guardianId, kind: 'primary' as const, state: s },
    });
    const students = [
      g('a', 'pending_activation'),
      g('a', 'pending_activation'),
      g('b', 'active'),
      g('c', 'blocked'),
      { primaryGuardian: null },
    ];
    expect(letterGuardians(students, false).map((x) => x.guardianId)).toEqual(['a']);
    expect(letterGuardians(students, true).map((x) => x.guardianId)).toEqual(['a', 'b']);
  });
});

describe('guardian page', () => {
  it('with SMS: welcome SMS, no sign-in codes', async () => {
    await start();
    show(<GuardianDetail guardianId={guardian(DEMO.phones.pending).id} />);
    await button('Send welcome SMS');
    expect(screen.queryByRole('region', { name: 'Sign-in' })).toBeNull();
  });

  it('shows a code once, asks before replacing it, and can cancel it', async () => {
    await start('school_codes');
    const g = guardian(DEMO.phones.pending);
    env.db.state.signInCodes = [];
    show(<GuardianDetail guardianId={g.id} />);
    const make = await button('Show sign-in code');
    await waitFor(() => expect((make as HTMLButtonElement).disabled).toBe(false));
    expect(screen.queryByRole('button', { name: 'Send welcome SMS' })).toBeNull();
    await userEvent.click(make);
    await waitFor(() => expect(codesOf(g.id)).toHaveLength(1));
    const first = codesOf(g.id)[0]!;
    expect(await screen.findByText(spellNumber(first.number!))).toBeTruthy();
    expect(state.made).toEqual([expect.stringContaining(first.qr!)]);
    await userEvent.click(await button('Close'));
    expect(screen.queryByText(spellNumber(first.number!))).toBeNull();

    await screen.findByText('Not used yet');
    await userEvent.click(await button('Link or letter'));
    await userEvent.click(await button('Make new code'));
    await waitFor(() => expect(codesOf(g.id)).toHaveLength(2));
    const second = codesOf(g.id)[0]!;
    expect(codesOf(g.id)[1]!.state).toBe('revoked');
    expect(await screen.findByText(spellCode(second.code!))).toBeTruthy();
    expect(screen.queryByText(second.code!)).toBeNull();
    await userEvent.click(await button('Close'));

    await screen.findByText('Stopped'); // the list is fresh
    await userEvent.click(await button('Stop code'));
    const dialog = screen.getByRole('dialog');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Stop code' }));
    await waitFor(() => expect(codesOf(g.id)[0]!.state).toBe('revoked'));
  });

  it('says when a code was used while it is shown', async () => {
    await start('school_codes');
    const g = guardian(DEMO.phones.pending);
    env.db.state.signInCodes = [];
    show(<GuardianDetail guardianId={g.id} />);
    const make = await button('Show sign-in code');
    await waitFor(() => expect((make as HTMLButtonElement).disabled).toBe(false));
    await userEvent.click(make);
    await waitFor(() => expect(codesOf(g.id)).toHaveLength(1));
    const c = codesOf(g.id)[0]!;
    await screen.findByText(spellNumber(c.number!));
    Object.assign(c, { state: 'used', usedAt: env.db.nowIso(), usedOnModel: 'Pixel 9' });
    expect(await screen.findByText('Code used', undefined, { timeout: 8000 })).toBeTruthy();
    expect(screen.queryByText(spellNumber(c.number!))).toBeNull();
  }, 15_000);

  it('a guardian in the 30-day wait: offers an early transfer', async () => {
    await start('school_codes');
    const g = guardian(DEMO.phones.conflictInCooldown);
    show(<GuardianDetail guardianId={g.id} />);
    const make = await button('Show sign-in code');
    await waitFor(() => expect((make as HTMLButtonElement).disabled).toBe(false));
    await userEvent.click(make);
    const notice = (await screen.findByText('Is this a new phone?')).closest('dialog')!;
    await userEvent.click(within(notice).getByRole('button', { name: 'Allow early transfer' }));
    await screen.findByText(/they still need a sign-in code/);
    await userEvent.type(screen.getByLabelText(/How did you verify this/), 'Came with ID');
    await userEvent.click(await button('Allow once'));
    expect(await screen.findByText('Early transfer allowed')).toBeTruthy();
  });

  it.each(['approve', 'refuse'] as const)('a waiting phone: %s', async (decision) => {
    await start('school_codes');
    const inv = env.db.state.invitations.find(
      (i) =>
        i.tenantId === DEMO.greenfield && i.state === 'pending' && i.expiresAt > env.db.nowIso(),
    )!;
    const g = env.db.state.guardians.find((x) => x.id === inv.guardianId)!;
    // No other profile or phone may exist for this number.
    env.db.state.devices = env.db.state.devices.filter((d) => d.userId !== g.userId);
    inv.state = 'awaiting_approval';
    inv.claim = {
      claimId: crypto.randomUUID(),
      token: 'test',
      deviceId: crypto.randomUUID(),
      platform: 'android',
      model: 'Pixel 9',
      claimedAt: env.db.nowIso(),
      fullName: null,
      termsVersion: null,
      completed: false,
    };
    show(<GuardianDetail guardianId={g.id} />);
    await screen.findByText(/Pixel 9/);
    expect(screen.queryByRole('button', { name: 'Show sign-in code' })).toBeNull();
    const approve = decision === 'approve';
    await userEvent.click(await button(approve ? 'Approve phone' : 'Refuse'));
    const dialog = screen.getByRole('dialog');
    await userEvent.click(
      within(dialog).getByRole('button', { name: approve ? 'Approve' : 'Refuse' }),
    );
    await waitFor(() => expect(g.state).toBe(approve ? 'active' : 'revoked'));
    expect(inv.state).toBe(approve ? 'redeemed' : 'revoked');
  });

  it('is not shown without the permission, and cannot be changed in a read-only session', async () => {
    await start('school_codes');
    const { id } = guardian(DEMO.phones.pending);
    state.can = (p) => p !== 'school.guardians.sign_in_codes';
    const calls = vi.spyOn(state.client as HomeBellClient, 'GET');
    const view = show(<GuardianDetail guardianId={id} />);
    await screen.findByText(/activate with a sign-in code/);
    expect(screen.queryByRole('region', { name: 'Sign-in' })).toBeNull();
    expect(
      calls.mock.calls.some(([p]) => String(p).includes('/guardians/{guardianId}/sign-in')),
    ).toBe(false);
    view.unmount();

    state.can = () => true;
    state.canWrite = false;
    show(<GuardianDetail guardianId={id} />);
    await screen.findByText('Not used yet');
    expect(screen.queryByRole('button', { name: 'Show sign-in code' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Stop code' })).toBeNull();
  });

  it('the number of an additional guardian cannot be changed', async () => {
    await start('school_codes');
    const g = env.db.state.guardians.find(
      (x) => x.tenantId === DEMO.greenfield && x.kind === 'additional' && x.state === 'active',
    )!;
    show(<GuardianDetail guardianId={g.id} />);
    await button('Show sign-in code');
    await userEvent.click(await button('Edit'));
    expect(screen.getByLabelText<HTMLInputElement>('Mobile number').disabled).toBe(true);
  });
});

describe('letters for a class', () => {
  it('prints one letter per guardian, without the children', async () => {
    await start('school_codes');
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    const g = guardian(DEMO.phones.pending);
    const link = env.db.state.links.find((l) => l.guardianId === g.id && !l.removedAt)!;
    const student = env.db.state.students.find((s) => s.id === link.studentId)!;
    show(<LettersPage />);
    const select = await screen.findByLabelText('Class');
    await waitFor(() => expect(select.querySelectorAll('option').length).toBeGreaterThan(1));
    await userEvent.selectOptions(select, student.classId);
    await screen.findByText(g.fullName);
    await userEvent.click(await button(/^Make \d+ letters?$/));
    await userEvent.click(await button('Make letters'));
    let paper = '';
    await waitFor(() => expect(print).toHaveBeenCalledTimes(1));
    // Print again and read the sheet while the print window would be open.
    print.mockImplementation(() => {
      paper = document.querySelector('.hb-print')!.textContent;
    });
    await waitFor(
      async () => expect(((await button('Print')) as HTMLButtonElement).disabled).toBe(false),
      { timeout: 3000 },
    );
    await userEvent.click(await button('Print'));
    await waitFor(() => expect(paper).not.toBe(''));
    const mine = codesOf(g.id).find((c) => c.state === 'open')!;
    expect(mine.kind).toBe('link');
    expect(paper).toContain(spellCode(mine.code!));
    expect(paper).toContain(g.fullName);
    expect(paper).not.toContain(student.firstName);
    expect(print).toHaveBeenCalledTimes(2);
    expect(document.querySelector('.hb-print')).not.toBeNull(); // tablets print after print() returned
    await userEvent.click(await button('Done'));
    expect(document.querySelector('.hb-print')).toBeNull();
  });

  it('is not available with SMS', async () => {
    await start();
    show(<LettersPage />);
    await screen.findByText('Letters are not available');
  });
});
