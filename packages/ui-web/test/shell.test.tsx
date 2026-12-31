import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { AppShell, Icon, type NavItem } from '../src';

const nav: NavItem[] = [
  {
    href: '/queue',
    label: 'Live queue',
    group: 'Daily',
    icon: <Icon name="queue" />,
    active: true,
  },
  { href: '/overview', label: 'Overview', group: 'Daily', icon: <Icon name="overview" /> },
  { href: '/students', label: 'Students', group: 'People', icon: <Icon name="students" /> },
];

const shell = (items = nav) => (
  <AppShell
    brand={<span>Greenfield Academy</span>}
    brandMark={<span>Mark</span>}
    nav={items}
    userName="Harper Grant"
    userRole="School admin"
    user={<button type="button">Sign out</button>}
  >
    <h1>Page</h1>
  </AppShell>
);

/** jsdom has no matchMedia: answer min-width queries for a window this wide. */
const windowWidth = (px: number) =>
  vi.stubGlobal('matchMedia', (q: string) => ({
    matches: px >= Number(/min-width: (\d+)px/.exec(q)?.[1]),
    addEventListener: () => {},
    removeEventListener: () => {},
  }));

describe('AppShell', () => {
  beforeEach(() => {
    window.localStorage.clear();
    windowWidth(1440);
  });

  it('groups the menu and marks the current page', () => {
    render(shell());
    const menu = screen.getByRole('navigation', { name: 'Main' });
    expect(within(menu).getAllByText('Daily')).toHaveLength(1);
    expect(within(menu).getByText('People')).toBeInTheDocument();
    expect(within(menu).getByRole('link', { name: 'Live queue' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(within(menu).getByRole('link', { name: 'Students' })).not.toHaveAttribute(
      'aria-current',
    );
  });

  it('folds to icons that keep their names, and remembers the choice', async () => {
    const { unmount } = render(shell());
    await userEvent.click(screen.getByRole('button', { name: 'Collapse sidebar' }));
    expect(screen.getByRole('link', { name: 'Students' })).toBeInTheDocument();
    unmount();
    render(shell());
    expect(screen.getByRole('button', { name: 'Expand sidebar' })).toBeInTheDocument();
  });

  it('starts folded on a small laptop', () => {
    windowWidth(1100);
    render(shell());
    expect(screen.getByRole('button', { name: 'Expand sidebar' })).toBeInTheDocument();
  });

  it('opens over the page on a small laptop, and closes on Escape, outside or a new page', async () => {
    windowWidth(1100);
    // A choice saved on a big screen does not squeeze a small one.
    window.localStorage.setItem('hb.sidebar', 'full');
    const { rerender } = render(shell());
    const open = () => userEvent.click(screen.getByRole('button', { name: 'Expand sidebar' }));
    const closed = () => expect(screen.queryByTestId('sidebar-backdrop')).not.toBeInTheDocument();
    closed();
    await open();
    await userEvent.keyboard('{Escape}');
    closed();
    expect(screen.getByRole('button', { name: 'Expand sidebar' })).toHaveFocus();
    await open();
    await userEvent.click(screen.getByTestId('sidebar-backdrop'));
    closed();
    await open();
    rerender(shell(nav.map((n) => ({ ...n, active: n.href === '/students' }))));
    closed();
    expect(window.localStorage.getItem('hb.sidebar')).toBe('full');
  });

  it('opens the account panel, and Escape closes it and returns the focus', async () => {
    render(shell());
    const account = screen.getByRole('button', { name: 'Account: Harper Grant' });
    await userEvent.click(account);
    expect(account).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeInTheDocument();
    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('button', { name: 'Sign out' })).not.toBeInTheDocument();
    expect(account).toHaveFocus();
  });

  it('opens the drawer on a phone and closes it on a new page', async () => {
    windowWidth(375);
    const { rerender } = render(shell());
    await userEvent.click(screen.getByRole('button', { name: 'Open navigation' }));
    const drawer = screen.getByRole('dialog', { name: 'Navigation' });
    expect(within(drawer).getByRole('link', { name: 'Students' })).toBeInTheDocument();
    rerender(shell(nav.map((n) => ({ ...n, active: n.href === '/students' }))));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('closes the drawer when the browser closes the dialog (Escape)', async () => {
    windowWidth(375);
    render(shell());
    await userEvent.click(screen.getByRole('button', { name: 'Open navigation' }));
    fireEvent(screen.getByRole('dialog'), new Event('close'));
    expect(screen.queryByRole('button', { name: 'Close navigation' })).not.toBeInTheDocument();
  });
});
