'use client';
import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { Badge, Button, Card, Input, LoadingState, useToast } from '@homebell/ui-web';
import { messageFor, useApi } from '@homebell/web-core';
import { schoolKey, useSchool } from '@/lib/school';
import { t } from '@homebell/copy';

/** Classes & sections (dismissal grouping). Delete is only allowed when empty. */
export function ClassesManager() {
  const { tenantId, canWrite, can } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const key = schoolKey(tenantId, 'classes');
  const classes = useQuery({
    queryKey: key,
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/classes', { params: { path: { tenantId } } })),
  });
  const [newClass, setNewClass] = useState('');
  const [newSection, setNewSection] = useState<Record<string, string>>({});
  const done = (msg: string) => {
    void qc.invalidateQueries({ queryKey: key });
    toast(msg);
  };
  const fail = (e: unknown) => toast(messageFor(e), 'danger');
  const addClass = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/classes', {
          params: { path: { tenantId } },
          body: { name: newClass.trim(), sortOrder: (classes.data?.items.length ?? 0) + 1 },
        }),
      ),
    onSuccess: () => {
      setNewClass('');
      done(t('school.classes.classAdded'));
    },
    onError: fail,
  });
  const delClass = useMutation({
    mutationFn: (id: string) =>
      client
        .DELETE('/v1/t/{tenantId}/classes/{classId}', {
          params: { path: { tenantId, classId: id } },
        })
        .then((r) => {
          if (!r.response.ok) throw r.error;
        }),
    onSuccess: () => done(t('school.classes.classRemoved')),
    onError: () => toast(t('school.classes.moveOrRemoveThe'), 'danger'),
  });
  const addSection = useMutation({
    mutationFn: (classId: string) =>
      unwrap(
        client.POST('/v1/t/{tenantId}/classes/{classId}/sections', {
          params: { path: { tenantId, classId } },
          body: { name: newSection[classId]!.trim() },
        }),
      ),
    onSuccess: (_d, classId) => {
      setNewSection((x) => ({ ...x, [classId]: '' }));
      done(t('school.classes.sectionAdded'));
    },
    onError: fail,
  });
  const delSection = useMutation({
    mutationFn: (id: string) =>
      client
        .DELETE('/v1/t/{tenantId}/sections/{sectionId}', {
          params: { path: { tenantId, sectionId: id } },
        })
        .then((r) => {
          if (!r.response.ok) throw r.error;
        }),
    onSuccess: () => done(t('school.classes.sectionRemoved')),
    onError: () => toast(t('school.classes.moveOrRemoveThe'), 'danger'),
  });
  const writable = canWrite && can('school.students.write');
  return (
    <Card
      title={t('school.classes.classesSections')}
      description={t('school.classes.usedToGroupStudents')}
    >
      {classes.isPending ? (
        <LoadingState rows={3} />
      ) : (
        <div className="flex flex-col gap-3">
          {classes.data?.items.map((c) => (
            <div key={c.id} className="rounded-lg border border-border p-3">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <p className="font-medium">
                  <bdi>{c.name}</bdi>{' '}
                  <span className="text-sm font-normal text-text-muted">
                    {t('school.classes.studentCount', { count: c.studentCount })}
                  </span>
                </p>
                {writable && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={c.studentCount > 0}
                    onClick={() => delClass.mutate(c.id)}
                    aria-label={t('school.classes.removeClass', { name: c.name })}
                  >
                    {t('school.classes.remove')}
                  </Button>
                )}
              </div>
              <div className="mt-2 flex flex-wrap items-center gap-2">
                {c.sections.map((s) => (
                  <Badge key={s.id}>
                    {s.name} ({s.studentCount})
                    {writable && s.studentCount === 0 && (
                      <button
                        type="button"
                        aria-label={t('school.classes.removeSection', { name: s.name })}
                        className="ms-1"
                        onClick={() => delSection.mutate(s.id)}
                      >
                        ×
                      </button>
                    )}
                  </Badge>
                ))}
                {writable && (
                  <form
                    className="flex gap-1"
                    onSubmit={(e) => {
                      e.preventDefault();
                      if (newSection[c.id]?.trim()) addSection.mutate(c.id);
                    }}
                  >
                    <Input
                      aria-label={t('school.classes.newSectionIn', { class: c.name })}
                      placeholder={t('school.classes.newSection')}
                      className="h-8 w-32"
                      value={newSection[c.id] ?? ''}
                      onChange={(e) => setNewSection((x) => ({ ...x, [c.id]: e.target.value }))}
                    />
                    <Button type="submit" size="sm" variant="secondary">
                      {t('school.classes.add')}
                    </Button>
                  </form>
                )}
              </div>
            </div>
          ))}
          {writable && (
            <form
              className="flex gap-2"
              onSubmit={(e) => {
                e.preventDefault();
                if (newClass.trim()) addClass.mutate();
              }}
            >
              <Input
                aria-label={t('school.classes.newClassName')}
                placeholder={t('school.classes.newClassEG')}
                value={newClass}
                onChange={(e) => setNewClass(e.target.value)}
              />
              <Button
                type="submit"
                loading={addClass.isPending}
                className="shrink-0 whitespace-nowrap"
              >
                {t('school.classes.addClass')}
              </Button>
            </form>
          )}
        </div>
      )}
    </Card>
  );
}
