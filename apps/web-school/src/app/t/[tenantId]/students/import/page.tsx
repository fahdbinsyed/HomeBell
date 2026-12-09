'use client';
import { useRouter } from 'next/navigation';
import { useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { ImportJob } from '@homebell/contracts';
import {
  Badge,
  Banner,
  Button,
  Card,
  Checkbox,
  DataTable,
  PageHeader,
  StatCard,
  useToast,
} from '@homebell/ui-web';
import { messageFor, useApi, useIdempotencyKey } from '@homebell/web-core';
import { useImportTemplate } from '@/lib/import-template';
import { schoolKey, useSchool } from '@/lib/school';
import { t } from '@homebell/copy';

export default function ImportPage() {
  const { tenantId } = useSchool();
  const { client } = useApi();
  const router = useRouter();
  const qc = useQueryClient();
  const toast = useToast();
  const idem = useIdempotencyKey();
  const fileRef = useRef<HTMLInputElement>(null);
  const [job, setJob] = useState<ImportJob | null>(null);
  const [skipErrors, setSkipErrors] = useState(false);
  const [onlyProblems, setOnlyProblems] = useState(true);

  const downloadTemplate = useImportTemplate();
  const upload = useMutation({
    mutationFn: (file: File) =>
      unwrap(
        client.POST('/v1/t/{tenantId}/imports', {
          params: { path: { tenantId } },
          body: { type: 'students_with_guardians', file: file as unknown as string },
          bodySerializer: (b) => {
            const fd = new FormData();
            fd.set('type', b.type);
            fd.set('file', b.file as unknown as Blob);
            return fd;
          },
        }),
      ),
    onSuccess: setJob,
  });
  const rows = useQuery({
    queryKey: schoolKey(tenantId, 'import', job?.id, onlyProblems),
    queryFn: async () => {
      const all = await unwrap(
        client.GET('/v1/t/{tenantId}/imports/{importId}/rows', {
          params: { path: { tenantId, importId: job!.id }, query: { limit: 100 } },
        }),
      );
      return onlyProblems ? all.items.filter((r) => r.status !== 'valid') : all.items;
    },
    enabled: !!job,
  });
  const commit = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/imports/{importId}/commit', {
          params: {
            path: { tenantId, importId: job!.id },
            header: { 'Idempotency-Key': idem.key() },
          },
          body: { skipErrorRows: skipErrors },
        }),
      ),
    onSuccess: (j) => {
      idem.next();
      setJob(j);
      void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'students') });
      toast(
        t('school.import.complete', {
          added: j.summary.studentsToCreate,
          updated: j.summary.studentsToUpdate,
        }),
      );
    },
  });

  return (
    <>
      <PageHeader
        title={t('school.import.importStudentsGuardians')}
        breadcrumbs={[
          { label: t('school.import.students'), href: `/t/${tenantId}/students` },
          { label: t('school.import.crumb') },
        ]}
        description={t('school.import.uploadACsvNothing')}
      />
      <div className="flex flex-col gap-6">
        <Card title={t('school.import.n1Upload')}>
          <div className="flex flex-wrap items-center gap-3">
            <Button variant="secondary" onClick={downloadTemplate}>
              {t('school.import.downloadTemplate')}
            </Button>
            <input
              ref={fileRef}
              type="file"
              accept=".csv,text/csv"
              className="text-sm file:me-3 file:h-[42px] file:rounded-md file:border file:border-border-strong file:bg-surface file:px-4 file:text-sm file:font-bold"
              aria-label={t('school.import.csvFile')}
              onChange={(e) => {
                const f = e.target.files?.[0];
                if (f) {
                  setJob(null);
                  upload.mutate(f);
                }
              }}
            />
            {upload.isPending && <Badge tone="info">{t('school.import.checkingFile')}</Badge>}
          </div>
          {upload.error && (
            <div className="mt-4">
              <Banner tone="danger">{messageFor(upload.error)}</Banner>
            </div>
          )}
        </Card>
        {job && (
          <Card title={t('school.import.n2Review')} description={job.fileName}>
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
              <StatCard label={t('school.import.rows')} value={job.summary.totalRows} />
              <StatCard
                label={t('school.import.ready')}
                value={job.summary.validRows + job.summary.warningRows}
                tone="success"
                hint={t('school.import.willUpdate', { count: job.summary.warningRows })}
              />
              <StatCard
                label={t('school.import.errors')}
                value={job.summary.errorRows}
                tone={job.summary.errorRows ? 'danger' : undefined}
              />
              <StatCard
                label={t('school.import.newGuardians')}
                value={job.summary.guardiansToCreate}
                hint={t('school.import.existingLinked', { count: job.summary.guardiansToLink })}
              />
            </div>
            <div className="mt-4 flex items-center justify-between">
              <Checkbox
                label={t('school.import.showOnlyRowsWith')}
                checked={onlyProblems}
                onChange={(e) => setOnlyProblems(e.target.checked)}
              />
            </div>
            <div className="mt-3">
              <DataTable
                caption={t('school.import.importRows')}
                rows={rows.data}
                loading={rows.isPending}
                rowKey={(r) => String(r.rowNumber)}
                empty={{
                  title: t('school.import.noProblemsFound'),
                  description: t('school.import.allReady'),
                }}
                columns={[
                  { key: 'n', header: t('school.import.row'), cell: (r) => r.rowNumber },
                  {
                    key: 's',
                    header: t('school.import.status'),
                    cell: (r) => (
                      <Badge
                        tone={
                          r.status === 'error'
                            ? 'danger'
                            : r.status === 'warning'
                              ? 'warning'
                              : 'success'
                        }
                      >
                        {r.status}
                      </Badge>
                    ),
                  },
                  {
                    key: 'st',
                    header: t('school.import.student'),
                    cell: (r) =>
                      `${r.data.student_first_name ?? ''} ${r.data.student_last_name ?? ''}`,
                  },
                  {
                    key: 'g',
                    header: t('school.import.guardian'),
                    cell: (r) =>
                      `${r.data.guardian_full_name ?? ''} · ${r.data.guardian_phone ?? ''}`,
                    hideOnMobile: true,
                  },
                  {
                    key: 'm',
                    header: t('school.import.messages'),
                    cell: (r) => (
                      <ul className="text-xs">
                        {r.messages.map((m, i) => (
                          <li
                            key={i}
                            className={r.status === 'error' ? 'text-danger-fg' : 'text-text-muted'}
                          >
                            {m.message}
                          </li>
                        ))}
                      </ul>
                    ),
                  },
                ]}
              />
            </div>
          </Card>
        )}
        {job && (
          <Card title={t('school.import.n3Import')}>
            {job.status === 'completed' ? (
              <div className="flex flex-wrap items-center gap-3">
                <Banner tone="success">{t('school.import.importCompleted')}</Banner>
                <Button onClick={() => router.push(`/t/${tenantId}/students`)}>
                  {t('school.import.viewStudents')}
                </Button>
              </div>
            ) : (
              <div className="flex flex-col gap-4">
                {commit.error && <Banner tone="danger">{messageFor(commit.error)}</Banner>}
                {job.summary.errorRows > 0 && (
                  <Checkbox
                    label={t('school.import.skipErrors', { count: job.summary.errorRows })}
                    checked={skipErrors}
                    onChange={(e) => setSkipErrors(e.target.checked)}
                  />
                )}
                <div>
                  <Button
                    loading={commit.isPending}
                    disabled={job.summary.errorRows > 0 && !skipErrors}
                    onClick={() => commit.mutate()}
                  >
                    {t('school.import.importN', {
                      count: job.summary.totalRows - (skipErrors ? job.summary.errorRows : 0),
                    })}
                  </Button>
                </div>
              </div>
            )}
          </Card>
        )}
      </div>
    </>
  );
}
