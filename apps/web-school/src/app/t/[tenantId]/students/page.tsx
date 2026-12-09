'use client';
import { useRouter } from 'next/navigation';
import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import {
  dismissalEligibilityValues,
  type DismissalEligibility,
  type Student,
  type StudentStatus,
} from '@homebell/contracts';
import { labels, t } from '@homebell/copy';
import {
  Badge,
  Button,
  Card,
  DataTable,
  Input,
  LoadMore,
  PageHeader,
  PanelHint,
  Select,
  SplitLayout,
  StateBadge,
} from '@homebell/ui-web';
import { messageFor, useApi, usePagedList } from '@homebell/web-core';
import { StudentEditor } from '@/components/student-editor';
import { useImportTemplate } from '@/lib/import-template';
import { countLine, useOverviewCounts } from '@/lib/overview';
import { schoolKey, useSchool } from '@/lib/school';
import { useSelection } from '@/lib/selection';

export default function StudentsPage() {
  const { tenantId, can, canWrite, has } = useSchool();
  const { client } = useApi();
  const router = useRouter();
  const sel = useSelection((id) => `/t/${tenantId}/students/${id}`);
  const counts = useOverviewCounts()?.students;
  const downloadTemplate = useImportTemplate();
  const [q, setQ] = useState('');
  const [classId, setClassId] = useState('');
  const [status, setStatus] = useState<StudentStatus | ''>('active');
  const [eligibility, setEligibility] = useState<DismissalEligibility | ''>('');
  const classes = useQuery({
    queryKey: schoolKey(tenantId, 'classes'),
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/classes', { params: { path: { tenantId } } })),
  });
  const filters = { q, classId, status, eligibility };
  const list = usePagedList<Student>(schoolKey(tenantId, 'students', filters), (cursor) =>
    unwrap(
      client.GET('/v1/t/{tenantId}/students', {
        params: {
          path: { tenantId },
          query: {
            q: q || undefined,
            classId: classId || undefined,
            status: status || undefined,
            eligibility: eligibility || undefined,
            cursor,
            limit: 25,
          },
        },
      }),
    ),
  );
  const writable = canWrite && can('school.students.write');
  return (
    <>
      <PageHeader
        title={t('school.students.title')}
        description={
          counts
            ? countLine([
                [counts.active, t('school.students.countActive', { count: counts.active })],
                [counts.onHold, t('school.students.countOnHold', { count: counts.onHold })],
                [counts.inactive, t('school.students.countInactive', { count: counts.inactive })],
              ])
            : t('school.students.description')
        }
        actions={
          writable && (
            <>
              {has('imports.csv') && can('school.imports.write') && (
                <>
                  <Button variant="secondary" onClick={() => void downloadTemplate()}>
                    {t('school.students.downloadTemplate')}
                  </Button>
                  <Button
                    variant="secondary"
                    onClick={() => router.push(`/t/${tenantId}/students/import`)}
                  >
                    {t('school.students.importCsv')}
                  </Button>
                </>
              )}
              <Button onClick={() => router.push(`/t/${tenantId}/students/new`)}>
                {t('school.students.add')}
              </Button>
            </>
          )
        }
      />
      <SplitLayout
        aside={
          sel.selected ? (
            <StudentEditor
              key={sel.selected}
              studentId={sel.selected}
              onClose={sel.clear}
              onDirty={sel.setDirty}
            />
          ) : (
            <PanelHint>{t('school.students.choose')}</PanelHint>
          )
        }
      >
        <Card>
          <div className="mb-3 grid gap-2 md:grid-cols-[minmax(0,1fr)_auto_auto_auto]">
            <Input
              type="search"
              placeholder={t('school.students.search')}
              aria-label={t('school.students.searchLabel')}
              value={q}
              onChange={(e) => setQ(e.target.value)}
            />
            <Select
              aria-label={t('school.students.class')}
              value={classId}
              onChange={(e) => setClassId(e.target.value)}
              placeholder={t('school.students.allClasses')}
              options={(classes.data?.items ?? []).map((c) => ({ value: c.id, label: c.name }))}
            />
            <Select
              aria-label={t('school.students.status')}
              value={status}
              onChange={(e) => setStatus(e.target.value as StudentStatus | '')}
              placeholder={t('school.students.anyStatus')}
              options={[
                { value: 'active', label: t('school.students.active') },
                { value: 'inactive', label: t('school.students.inactive') },
              ]}
            />
            <Select
              aria-label={t('school.students.eligibility')}
              value={eligibility}
              onChange={(e) => setEligibility(e.target.value as DismissalEligibility | '')}
              placeholder={t('school.students.anyEligibility')}
              options={dismissalEligibilityValues.map((x) => ({
                value: x,
                label: labels.eligibility[x],
              }))}
            />
          </div>
          <DataTable
            caption={t('school.students.title')}
            rows={list.items}
            loading={list.isPending}
            error={list.error ? messageFor(list.error) : null}
            onRetry={() => list.refetch()}
            rowKey={(s) => s.id}
            bare
            selectedKey={sel.selected}
            onRowClick={(s) => sel.select(s.id)}
            empty={{
              title: t('school.students.noneFound'),
              description: writable ? t('school.students.addOrImport') : undefined,
            }}
            columns={[
              {
                key: 'id',
                header: t('school.students.id'),
                cell: (s) => s.externalRef ?? '—',
                hideOnMobile: true,
              },
              {
                key: 'n',
                header: t('school.students.student'),
                cell: (s) => (
                  <span className="inline-flex flex-wrap items-center gap-1.5">
                    <bdi className="font-bold">
                      {s.preferredName ?? s.firstName} {s.lastName}
                    </bdi>
                    {s.restrictionsNote && (
                      <Badge tone="warning">{t('school.students.restriction')}</Badge>
                    )}
                    {s.dismissalEligibility !== 'eligible' && (
                      <StateBadge
                        group="eligibility"
                        value={s.dismissalEligibility}
                        label={labels.eligibility[s.dismissalEligibility]}
                      />
                    )}
                  </span>
                ),
              },
              {
                key: 'c',
                header: t('school.students.class'),
                cell: (s) => (
                  <bdi>{`${s.className}${s.sectionName ? ` ${s.sectionName}` : ''}`}</bdi>
                ),
              },
              {
                key: 'g',
                header: t('school.students.guardians'),
                cell: (s) => (
                  <>
                    {s.guardianCount}
                    {!s.primaryGuardian && (
                      <span className="text-danger-fg"> · {t('school.students.noPrimary')}</span>
                    )}
                  </>
                ),
                hideOnMobile: true,
              },
              {
                key: 's',
                header: t('school.students.status'),
                cell: (s) => (
                  <StateBadge
                    group="student"
                    value={s.status}
                    label={
                      s.status === 'active'
                        ? t('school.students.active')
                        : t('school.students.inactive')
                    }
                  />
                ),
              },
            ]}
            footer={
              <LoadMore
                hasMore={!!list.hasNextPage}
                loading={list.isFetchingNextPage}
                onClick={() => list.fetchNextPage()}
                shown={list.items?.length}
                total={list.total}
              />
            }
          />
        </Card>
      </SplitLayout>
    </>
  );
}
