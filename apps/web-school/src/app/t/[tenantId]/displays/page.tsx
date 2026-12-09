'use client';
import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { Display } from '@homebell/contracts';
import { formatDate, formatRelative, t, toAsciiDigits } from '@homebell/copy';
import {
  Badge,
  Banner,
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorState,
  Field,
  Input,
  LoadingState,
  PageHeader,
  Panel,
  SplitLayout,
  useToast,
} from '@homebell/ui-web';
import { messageFor, useApi } from '@homebell/web-core';
import { schoolKey, useSchool } from '@/lib/school';

const DISPLAY_APP = process.env.NEXT_PUBLIC_DISPLAY_APP_URL ?? 'http://localhost:3002';

export default function DisplaysPage() {
  const { tenantId, canWrite, has } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  // The address goes in bold between the two halves of the sentence, in any language.
  const pairHint = t('school.displays.pairHint').split('{url}');
  const key = schoolKey(tenantId, 'displays');
  const displays = useQuery({
    queryKey: key,
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/displays', { params: { path: { tenantId } } })),
    refetchInterval: 30_000,
  });
  const codeRef = useRef<HTMLInputElement>(null);
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [zone, setZone] = useState('');
  const [revoking, setRevoking] = useState<Display | null>(null);
  const pair = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/displays/pair', {
          params: { path: { tenantId } },
          body: {
            pairingCode: code.replace(/[\s-]/g, ''),
            name: name.trim(),
            zone: zone.trim() || undefined,
          },
        }),
      ),
    onSuccess: (d) => {
      setCode('');
      setName('');
      setZone('');
      void qc.invalidateQueries({ queryKey: key });
      toast(t('school.displays.paired', { name: d.name }));
    },
  });
  const revoke = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/displays/{displayId}/revoke', {
          params: { path: { tenantId, displayId: revoking!.id } },
        }),
      ),
    onSuccess: () => {
      setRevoking(null);
      void qc.invalidateQueries({ queryKey: key });
      toast(t('school.displays.displayRemoved'));
    },
  });
  const { mock } = useApi();
  const pairable = canWrite && has('dismissal.display');
  const valid = code.replace(/[\s-]/g, '').length === 8 && !!name.trim();
  // QR code on the TV links here with ?pair=CODE.
  useEffect(() => {
    const fromQr = new URLSearchParams(window.location.search).get('pair');
    if (fromQr && pairable) {
      setCode(fromQr.toUpperCase());
      codeRef.current?.focus();
    }
  }, [pairable]);
  // Mock mode only: the display app keeps its own demo data, so simulate a screen waiting to pair here.
  const simulateScreen = async () => {
    const s = await unwrap(
      client.POST('/v1/display/pairing-sessions', { body: { appVersion: 'simulated' } }),
    );
    setCode(s.pairingCode);
    codeRef.current?.focus();
  };
  const items = displays.data?.items ?? [];
  const paired = items.filter((d) => d.state === 'active');
  const unpaired = items.filter((d) => d.state !== 'active');
  const row = (d: Display) => (
    <li
      key={d.id}
      className="flex flex-wrap items-center justify-between gap-3 rounded-[14px] border border-border p-3"
    >
      <div className="min-w-0">
        <p className="text-base font-bold leading-5">{d.name}</p>
        <p className="text-[13px] text-text-muted">
          {t('school.displays.meta', {
            where: d.zone
              ? t('school.displays.zone', { zone: d.zone })
              : t('school.displays.allRequests'),
            seen: formatRelative(d.lastHeartbeatAt),
            date: formatDate(d.pairedAt),
            name: d.pairedBy.displayName,
          })}
        </p>
      </div>
      <div className="flex items-center gap-2">
        {d.state === 'revoked' ? (
          <Badge>{t('school.displays.removed')}</Badge>
        ) : d.online ? (
          <Badge tone="success">{t('school.displays.online')}</Badge>
        ) : (
          <Badge tone="warning">{t('school.displays.offline')}</Badge>
        )}
        {canWrite && d.state === 'active' && (
          <Button variant="danger" onClick={() => setRevoking(d)}>
            {t('school.displays.remove')}
          </Button>
        )}
      </div>
    </li>
  );
  return (
    <>
      <PageHeader
        title={t('school.displays.tvDisplays')}
        description={
          displays.data
            ? `${paired.length} ${paired.length === 1 ? t('school.displays.tv') : t('school.displays.tvs')} paired · ${paired.filter((d) => d.online).length} online`
            : 'TVs that show the pickup queue.'
        }
      />
      {!has('dismissal.display') && (
        <div className="mb-4">
          <Banner tone="info">{t('school.displays.tvDisplaysArentIncluded')}</Banner>
        </div>
      )}
      <SplitLayout
        aside={
          pairable && (
            <Panel title={t('school.displays.pairANewDisplay')}>
              <p className="text-sm">
                {pairHint[0]}
                <strong className="break-all" dir="ltr">
                  {DISPLAY_APP}
                </strong>
                {pairHint[1]}
              </p>
              <form
                className="flex flex-col gap-3"
                onSubmit={(e) => {
                  e.preventDefault();
                  if (valid) pair.mutate();
                }}
              >
                {pair.error && <Banner tone="danger">{messageFor(pair.error)}</Banner>}
                <Field label={t('school.displays.codeShownOnThe')} required>
                  {(p) => (
                    <Input
                      {...p}
                      ref={codeRef}
                      value={code}
                      onChange={(e) => setCode(toAsciiDigits(e.target.value).toUpperCase())}
                      autoComplete="off"
                      className="max-w-[300px] text-2xl font-extrabold tracking-[6px]"
                      dir="ltr"
                      maxLength={9}
                    />
                  )}
                </Field>
                <Field label={t('school.displays.displayName')} required>
                  {(p) => (
                    <Input
                      {...p}
                      value={name}
                      placeholder={t('school.displays.frontGateTv')}
                      onChange={(e) => setName(e.target.value)}
                    />
                  )}
                </Field>
                <Field label={t('school.displays.zoneOptional')}>
                  {(p) => (
                    <Input
                      {...p}
                      value={zone}
                      placeholder={t('school.displays.allRequests')}
                      onChange={(e) => setZone(e.target.value)}
                    />
                  )}
                </Field>
                <div className="flex flex-wrap gap-2">
                  {mock && (
                    <Button variant="secondary" onClick={() => void simulateScreen()}>
                      {t('school.displays.simulateAScreenMock')}
                    </Button>
                  )}
                  <Button type="submit" loading={pair.isPending} disabled={!valid}>
                    {t('school.displays.pairDisplay')}
                  </Button>
                </div>
              </form>
              <p className="text-xs text-text-muted">{t('school.displays.aPairedDisplayCan')}</p>
            </Panel>
          )
        }
      >
        <Panel title={t('school.displays.pairedDisplays')}>
          {displays.error ? (
            <ErrorState
              message={messageFor(displays.error)}
              onRetry={() => void displays.refetch()}
            />
          ) : displays.isPending ? (
            <LoadingState rows={3} />
          ) : paired.length === 0 ? (
            <EmptyState
              title={t('school.displays.noDisplaysPaired')}
              description={
                <>
                  Open <code className="rounded bg-surface-muted px-1">{DISPLAY_APP}</code> in the
                  TV browser to get a code.
                </>
              }
            />
          ) : (
            <ul className="flex flex-col gap-2.5">{paired.map(row)}</ul>
          )}
        </Panel>
        {unpaired.length > 0 && (
          <Panel title={t('school.displays.removedDisplays')}>
            <ul className="flex flex-col gap-2.5">{unpaired.map(row)}</ul>
          </Panel>
        )}
      </SplitLayout>
      <ConfirmDialog
        open={!!revoking}
        onClose={() => setRevoking(null)}
        onConfirm={() => revoke.mutate()}
        loading={revoke.isPending}
        tone="danger"
        title={t('school.displays.removeTitle', { name: revoking?.name ?? '' })}
        description={t('school.displays.theScreenStopsShowing')}
        confirmLabel={t('school.displays.remove')}
      >
        {revoke.error && <Banner tone="danger">{messageFor(revoke.error)}</Banner>}
      </ConfirmDialog>
    </>
  );
}
