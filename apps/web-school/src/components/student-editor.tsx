'use client';
import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { Student } from '@homebell/contracts';
import { formatDate, labels, t } from '@homebell/copy';
import {
  Badge,
  Banner,
  Button,
  Choice,
  ConfirmDialog,
  ErrorState,
  LoadingState,
  Panel,
  StateBadge,
  useLink,
  useToast,
} from '@homebell/ui-web';
import { ApiError, fieldErrors, messageFor, useApi } from '@homebell/web-core';
import { StudentFormFields, type StudentFields } from '@/components/student-form';
import { schoolKey, useSchool } from '@/lib/school';

const fieldsOf = (s: Student): StudentFields => ({
  firstName: s.firstName,
  lastName: s.lastName,
  preferredName: s.preferredName ?? '',
  externalRef: s.externalRef ?? '',
  classId: s.classId,
  sectionId: s.sectionId ?? '',
  dismissalEligibility: s.dismissalEligibility,
  notes: s.notes ?? '',
  restrictionsNote: s.restrictionsNote ?? '',
});

/** Edit a student: side panel on the list, and the body of the student's own page. */
export function StudentEditor({
  studentId,
  onClose,
  onDirty,
}: {
  studentId: string;
  /** Called after Cancel. */
  onClose?: () => void;
  onDirty?: (dirty: boolean) => void;
}) {
  const { tenantId, can, canWrite } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const Link = useLink();
  const key = schoolKey(tenantId, 'student', studentId);
  const student = useQuery({
    queryKey: key,
    queryFn: async () => {
      const r = await client.GET('/v1/t/{tenantId}/students/{studentId}', {
        params: { path: { tenantId, studentId } },
      });
      const data = await unwrap(Promise.resolve(r));
      return { student: data, etag: r.response.headers.get('ETag') };
    },
  });
  const guardians = useQuery({
    queryKey: [...key, 'guardians'],
    queryFn: () =>
      unwrap(
        client.GET('/v1/t/{tenantId}/students/{studentId}/guardians', {
          params: { path: { tenantId, studentId } },
        }),
      ),
  });
  const [form, setForm] = useState<StudentFields | null>(null);
  const [confirm, setConfirm] = useState(false);
  const s = student.data?.student;
  useEffect(() => {
    if (s) setForm(fieldsOf(s));
  }, [s]);
  const initial = s ? fieldsOf(s) : null;
  const dirty = !!form && JSON.stringify(form) !== JSON.stringify(initial);
  useEffect(() => onDirty?.(dirty), [dirty]);
  const writable = canWrite && can('school.students.write');
  const save = useMutation({
    mutationFn: () =>
      unwrap(
        client.PATCH('/v1/t/{tenantId}/students/{studentId}', {
          params: {
            path: { tenantId, studentId },
            header: { 'If-Match': student.data?.etag ?? undefined },
          },
          body: {
            firstName: form!.firstName,
            lastName: form!.lastName,
            preferredName: form!.preferredName || null,
            externalRef: form!.externalRef || null,
            classId: form!.classId,
            sectionId: form!.sectionId || null,
            dismissalEligibility: form!.dismissalEligibility,
            notes: form!.notes || null,
            restrictionsNote: form!.restrictionsNote || null,
          },
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'students') });
      void qc.invalidateQueries({ queryKey: key });
      toast(t('school.studentEditor.studentSaved'));
    },
    onError: (e) => {
      if (e instanceof ApiError && e.code === 'PRECONDITION_FAILED')
        void qc.invalidateQueries({ queryKey: key });
    },
  });
  const toggle = useMutation({
    mutationFn: () =>
      s!.status === 'active'
        ? unwrap(
            client.POST('/v1/t/{tenantId}/students/{studentId}/deactivate', {
              params: { path: { tenantId, studentId } },
              body: {},
            }),
          )
        : unwrap(
            client.POST('/v1/t/{tenantId}/students/{studentId}/reactivate', {
              params: { path: { tenantId, studentId } },
              body: {},
            }),
          ),
    onSuccess: (r) => {
      setConfirm(false);
      void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'overview') });
      void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'students') });
      void qc.invalidateQueries({ queryKey: key });
      toast(
        r.status === 'active'
          ? t('school.studentEditor.studentReactivated')
          : t('school.studentEditor.studentDeactivatedPickupRequests'),
      );
    },
  });
  if (student.error)
    return <ErrorState message={messageFor(student.error)} onRetry={() => student.refetch()} />;
  if (student.isPending || !form) return <LoadingState rows={6} />;
  return (
    <Panel
      title={`${s!.preferredName ?? s!.firstName} ${s!.lastName}`}
      extra={
        <span className="text-[13px] text-text-muted">
          {s!.externalRef
            ? t('school.studentEditor.idLine', { id: s!.externalRef })
            : t('school.studentEditor.added', { date: formatDate(s!.createdAt) })}
        </span>
      }
    >
      <form
        onSubmit={(e) => {
          e.preventDefault();
          save.mutate();
        }}
        className="flex flex-col gap-3"
      >
        {save.error && <Banner tone="danger">{messageFor(save.error)}</Banner>}
        <fieldset disabled={!writable} className="contents">
          <StudentFormFields
            tenantId={tenantId}
            value={form}
            onChange={setForm}
            errors={fieldErrors(save.error)}
            showRestricted={can('school.students.write')}
          />
        </fieldset>
        <div className="flex flex-col gap-1.5">
          <span className="text-xs font-bold text-text-muted">
            {t('school.studentEditor.guardians')}
          </span>
          {guardians.error ? (
            <p className="text-sm text-danger-fg">{messageFor(guardians.error)}</p>
          ) : guardians.data?.items.length === 0 ? (
            <p className="text-sm text-danger-fg">{t('school.studentEditor.noGuardiansLinked')}</p>
          ) : (
            <ul className="flex flex-col gap-1.5">
              {guardians.data?.items.map((g) => (
                <li key={g.guardianId} className="text-sm">
                  <Link
                    href={`/t/${tenantId}/guardians/${g.guardianId}`}
                    className="hover:underline"
                  >
                    <bdi>{g.fullName}</bdi>
                  </Link>{' '}
                  · {labels.relationship[g.relationship]}{' '}
                  {g.isPrimary && <Badge tone="brand">{t('school.studentEditor.primary')}</Badge>}{' '}
                  {g.state !== 'active' && (
                    <StateBadge
                      group="guardian"
                      value={g.state}
                      label={labels.guardianState[g.state]}
                    />
                  )}
                </li>
              ))}
            </ul>
          )}
          <p className="text-xs text-text-muted">
            {t('school.studentEditor.addOrChangeGuardians')}
          </p>
        </div>
        <Choice
          label={t('school.studentEditor.status')}
          value={s!.status}
          disabled={!writable}
          options={[
            { value: 'active', label: t('school.studentEditor.active') },
            { value: 'inactive', label: t('school.studentEditor.inactive') },
          ]}
          onChange={(v) => v !== s!.status && setConfirm(true)}
        />
        {writable && (
          <div className="grid grid-cols-[120px_1fr] gap-2">
            <Button
              variant="secondary"
              onClick={() => {
                setForm(initial);
                save.reset();
                onClose?.();
              }}
            >
              {t('school.studentEditor.cancel')}
            </Button>
            <Button type="submit" loading={save.isPending}>
              {t('school.studentEditor.save')}
            </Button>
          </div>
        )}
      </form>
      <ConfirmDialog
        open={confirm}
        onClose={() => setConfirm(false)}
        onConfirm={() => toggle.mutate()}
        loading={toggle.isPending}
        tone={s!.status === 'active' ? 'danger' : 'primary'}
        title={
          s!.status === 'active'
            ? t('school.studentEditor.deactivateStudent')
            : t('school.studentEditor.reactivateStudent')
        }
        description={
          s!.status === 'active'
            ? t('school.studentEditor.guardiansWillNoLonger')
            : t('school.studentEditor.guardiansCanRequestPickup')
        }
        confirmLabel={
          s!.status === 'active'
            ? t('school.studentEditor.deactivate')
            : t('school.studentEditor.reactivate')
        }
      >
        {toggle.error && <Banner tone="danger">{messageFor(toggle.error)}</Banner>}
      </ConfirmDialog>
    </Panel>
  );
}
