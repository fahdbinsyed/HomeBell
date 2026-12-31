'use client';
import { useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { schoolRoleValues, type SchoolRole } from '@homebell/contracts';
import { formatDate, formatRelative, labels, t, type TextKey } from '@homebell/copy';
import {
  Badge,
  Banner,
  Button,
  Card,
  Choice,
  DataTable,
  ConfirmDialog,
  Field,
  Input,
  PageHeader,
  Panel,
  PanelHint,
  SplitLayout,
  StateBadge,
  useToast,
} from '@homebell/ui-web';
import { messageFor, useApi } from '@homebell/web-core';
import { countLine } from '@/lib/overview';
import { schoolKey, useSchool } from '@/lib/school';

const ROLE_HELP: Record<SchoolRole, TextKey> = {
  'school.admin': 'school.staff.roleHelp.admin',
  'school.dispatcher': 'school.staff.roleHelp.dispatcher',
  'school.front_desk': 'school.staff.roleHelp.front_desk',
  'school.reporting': 'school.staff.roleHelp.reporting',
};

export default function StaffPage() {
  const { tenantId, canWrite, me } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const key = schoolKey(tenantId, 'staff');
  const staff = useQuery({
    queryKey: key,
    queryFn: () => unwrap(client.GET('/v1/t/{tenantId}/staff', { params: { path: { tenantId } } })),
  });
  const refresh = () => qc.invalidateQueries({ queryKey: key });
  const [email, setEmail] = useState('');
  const [fullName, setFullName] = useState('');
  const [role, setRole] = useState<SchoolRole>('school.front_desk');
  const [panel, setPanel] = useState<
    { kind: 'invite' } | { kind: 'member' | 'invitation'; id: string } | null
  >(null);
  const [editRole, setEditRole] = useState<SchoolRole>('school.front_desk');
  const [confirm, setConfirm] = useState(false);
  const [search, setSearch] = useState('');
  const [roleFilter, setRoleFilter] = useState<SchoolRole | 'all'>('all');
  const panelRef = useRef<HTMLDivElement>(null);
  // On a small screen the panel is below the list, so bring it into view.
  const open = (p: typeof panel) => {
    setPanel(p);
    requestAnimationFrame(() => {
      if (!window.matchMedia('(min-width: 1024px)').matches)
        panelRef.current?.scrollIntoView({ block: 'start' });
    });
  };
  const members = staff.data?.members ?? [];
  const invitations = staff.data?.pendingInvitations ?? [];
  const editing =
    panel?.kind === 'member' ? (members.find((m) => m.membershipId === panel.id) ?? null) : null;
  const pending =
    panel?.kind === 'invitation' ? (invitations.find((i) => i.id === panel.id) ?? null) : null;
  const invite = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/staff-invitations', {
          params: { path: { tenantId } },
          body: { email: email.trim(), fullName: fullName.trim(), role },
        }),
      ),
    onSuccess: () => {
      setPanel(null);
      setEmail('');
      setFullName('');
      void refresh();
      toast(t('school.staff.invitationSent'));
    },
  });
  const revoke = useMutation({
    mutationFn: (id: string) =>
      client.DELETE('/v1/t/{tenantId}/staff-invitations/{invitationId}', {
        params: { path: { tenantId, invitationId: id } },
      }),
    onSuccess: () => {
      setPanel(null);
      void refresh();
      toast(t('school.staff.invitationRevoked'));
    },
  });
  const update = useMutation({
    mutationFn: async (op: 'role' | 'deactivate' | 'reactivate') => {
      const path = { tenantId, membershipId: editing!.membershipId };
      if (op === 'role')
        return unwrap(
          client.PATCH('/v1/t/{tenantId}/staff/{membershipId}', {
            params: { path },
            body: { role: editRole },
          }),
        );
      if (op === 'deactivate')
        return unwrap(
          client.POST('/v1/t/{tenantId}/staff/{membershipId}/deactivate', { params: { path } }),
        );
      return unwrap(
        client.POST('/v1/t/{tenantId}/staff/{membershipId}/reactivate', { params: { path } }),
      );
    },
    onSuccess: () => {
      setConfirm(false);
      void refresh();
      toast(t('school.staff.staffMemberUpdated'));
    },
  });
  type Row = {
    key: string;
    name: string;
    email: string;
    role: SchoolRole;
    you: boolean;
    status: 'active' | 'deactivated' | 'invited';
    mfa: boolean | null;
    lastLogin: string | null;
  };
  const needle = search.trim().toLowerCase();
  const rows: Row[] = [
    ...members.map((m): Row => ({
      key: `member:${m.membershipId}`,
      name: m.fullName,
      email: m.email ?? '',
      role: m.role,
      you: m.userId === me.userId,
      status: m.status === 'active' ? 'active' : 'deactivated',
      mfa: m.mfaEnabled,
      lastLogin: m.lastLoginAt ?? null,
    })),
    ...invitations.map((i): Row => ({
      key: `invitation:${i.id}`,
      name: i.fullName,
      email: i.email,
      role: i.role,
      you: false,
      status: 'invited',
      mfa: null,
      lastLogin: null,
    })),
  ].filter(
    (r) =>
      (roleFilter === 'all' || r.role === roleFilter) &&
      (!needle || `${r.name} ${r.email}`.toLowerCase().includes(needle)),
  );
  const roleOptions = schoolRoleValues.map((r) => ({ value: r, label: labels.schoolRole[r] }));
  const isMe = editing?.userId === me.userId;
  const active = members.filter((m) => m.status === 'active').length;
  const manageable = canWrite && !!editing && !isMe;

  const aside =
    panel?.kind === 'invite' ? (
      <Panel title={t('school.staff.addStaff')}>
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            invite.mutate();
          }}
        >
          {invite.error && <Banner tone="danger">{messageFor(invite.error)}</Banner>}
          <Field label={t('school.staff.fullName')} required>
            {(p) => <Input {...p} value={fullName} onChange={(e) => setFullName(e.target.value)} />}
          </Field>
          <Field label={t('school.staff.emailGetsTheInvite')} required>
            {(p) => (
              <Input {...p} type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
            )}
          </Field>
          <Choice
            variant="chip"
            label={t('school.staff.role')}
            value={role}
            onChange={setRole}
            options={roleOptions}
          />
          <p className="text-xs text-text-muted">{t(ROLE_HELP[role])}</p>
          <div className="grid grid-cols-[120px_1fr] gap-2">
            <Button variant="secondary" onClick={() => setPanel(null)}>
              {t('school.staff.cancel')}
            </Button>
            <Button
              type="submit"
              loading={invite.isPending}
              disabled={!/\S+@\S+\.\S+/.test(email) || !fullName.trim()}
            >
              {t('school.staff.sendInvitation')}
            </Button>
          </div>
        </form>
      </Panel>
    ) : editing ? (
      <Panel
        title={editing.fullName}
        extra={
          <StateBadge
            group="membership"
            value={editing.status}
            label={
              editing.status === 'active' ? t('school.staff.active') : t('school.staff.deactivated')
            }
          />
        }
      >
        {update.error && !confirm && <Banner tone="danger">{messageFor(update.error)}</Banner>}
        <p className="break-all text-sm">{editing.email}</p>
        <Choice
          variant="chip"
          label={t('school.staff.role')}
          value={editRole}
          onChange={setEditRole}
          options={roleOptions}
          disabled={!manageable}
        />
        <p className="text-xs text-text-muted">
          {isMe ? t('school.staff.notOwnRole') : t(ROLE_HELP[editRole])}
        </p>
        <Choice
          variant="chip"
          label={t('school.staff.status')}
          value={editing.status === 'active' ? 'active' : 'deactivated'}
          disabled={!manageable}
          options={[
            { value: 'active', label: t('school.staff.active') },
            { value: 'deactivated', label: t('school.staff.deactivated') },
          ]}
          onChange={(v) => {
            if ((v === 'active') !== (editing.status === 'active')) {
              update.reset();
              setConfirm(true);
            }
          }}
        />
        {manageable && (
          <div className="grid grid-cols-[120px_1fr] gap-2">
            <Button variant="secondary" onClick={() => setPanel(null)}>
              {t('school.staff.cancel')}
            </Button>
            <Button
              loading={update.isPending}
              disabled={editRole === editing.role}
              onClick={() => update.mutate('role')}
            >
              {t('school.staff.save')}
            </Button>
          </div>
        )}
      </Panel>
    ) : pending ? (
      <Panel
        title={pending.fullName}
        extra={<Badge tone="warning">{t('school.staff.inviteSent')}</Badge>}
      >
        <p className="break-all text-sm">{pending.email}</p>
        <p className="text-sm text-text-muted">
          {t('school.staff.inviteExpires', {
            role: labels.schoolRole[pending.role],
            date: formatDate(pending.expiresAt),
          })}
        </p>
        {canWrite && (
          <div>
            <Button
              variant="danger"
              loading={revoke.isPending}
              onClick={() => revoke.mutate(pending.id)}
            >
              {t('school.staff.revokeInvitation')}
            </Button>
          </div>
        )}
      </Panel>
    ) : (
      <PanelHint>{t('school.staff.chooseAPersonTo')}</PanelHint>
    );

  return (
    <>
      <PageHeader
        title={t('school.staff.staff')}
        description={
          staff.data
            ? countLine([
                [active, t('school.staff.countActive', { count: active })],
                [
                  members.length - active,
                  t('school.staff.countDeactivated', { count: members.length - active }),
                ],
                [invitations.length, t('school.staff.countPending', { count: invitations.length })],
              ])
            : t('school.staff.description')
        }
        actions={
          canWrite && (
            <Button onClick={() => open({ kind: 'invite' })}>{t('school.staff.addStaff')}</Button>
          )
        }
      />
      <SplitLayout aside={<div ref={panelRef}>{aside}</div>}>
        <Card>
          <div className="mb-3 flex flex-wrap items-center gap-2">
            <Input
              type="search"
              className="min-w-48 flex-1"
              placeholder={t('school.staff.searchNameOrEmail')}
              aria-label={t('school.staff.searchStaff')}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            <Choice
              variant="chip"
              hideLabel
              label={t('school.staff.filterByRole')}
              value={roleFilter}
              onChange={setRoleFilter}
              options={[{ value: 'all', label: t('school.staff.all') }, ...roleOptions]}
            />
          </div>
          <DataTable
            caption={t('school.staff.staff')}
            bare
            rows={staff.data ? rows : undefined}
            loading={staff.isPending}
            error={staff.error ? messageFor(staff.error) : null}
            onRetry={() => staff.refetch()}
            rowKey={(r) => r.key}
            selectedKey={panel && panel.kind !== 'invite' ? `${panel.kind}:${panel.id}` : null}
            empty={{ title: t('school.staff.noOneMatches') }}
            onRowClick={(r) => {
              const [kind, id] = r.key.split(':') as ['member' | 'invitation', string];
              update.reset();
              setEditRole(r.role);
              open({ kind, id });
            }}
            columns={[
              {
                key: 'n',
                header: t('school.staff.name'),
                cell: (r) => (
                  <>
                    <span className="block font-bold">
                      <bdi>{r.name}</bdi>
                      {r.you && (
                        <span className="ms-2 text-xs text-text-muted">
                          {t('school.staff.you')}
                        </span>
                      )}
                    </span>
                    {r.email && (
                      <span className="block text-xs text-text-muted">
                        <bdi>
                          {/* A long address may break after the @. */}
                          {r.email.split('@')[0]}@<wbr />
                          {r.email.split('@')[1]}
                        </bdi>
                      </span>
                    )}
                  </>
                ),
              },
              { key: 'r', header: t('school.staff.role'), cell: (r) => labels.schoolRole[r.role] },
              {
                key: 'm',
                header: t('school.staff.twoStep'),
                cell: (r) =>
                  r.mfa === null ? '—' : r.mfa ? t('school.staff.on') : t('school.staff.off'),
                hideOnMobile: true,
              },
              {
                key: 'l',
                header: t('school.staff.lastSignIn'),
                cell: (r) => formatRelative(r.lastLogin),
                hideOnMobile: true,
              },
              {
                key: 's',
                header: t('school.staff.status'),
                cell: (r) =>
                  r.status === 'invited' ? (
                    <Badge tone="warning">{t('school.staff.inviteSent')}</Badge>
                  ) : (
                    <StateBadge
                      group="membership"
                      value={r.status}
                      label={
                        r.status === 'active'
                          ? t('school.staff.active')
                          : t('school.staff.deactivated')
                      }
                    />
                  ),
              },
            ]}
          />
        </Card>
      </SplitLayout>
      <ConfirmDialog
        open={confirm && !!editing}
        onClose={() => setConfirm(false)}
        onConfirm={() => update.mutate(editing!.status === 'active' ? 'deactivate' : 'reactivate')}
        loading={update.isPending}
        tone={editing?.status === 'active' ? 'danger' : 'primary'}
        title={t(
          editing?.status === 'active'
            ? 'school.staff.deactivateTitle'
            : 'school.staff.reactivateTitle',
          { name: editing?.fullName ?? '' },
        )}
        description={
          editing?.status === 'active'
            ? t('school.staff.theyCanNoLonger')
            : t('school.staff.theyCanSignIn')
        }
        confirmLabel={
          editing?.status === 'active' ? t('school.staff.deactivate') : t('school.staff.reactivate')
        }
      >
        {update.error && <Banner tone="danger">{messageFor(update.error)}</Banner>}
      </ConfirmDialog>
    </>
  );
}
