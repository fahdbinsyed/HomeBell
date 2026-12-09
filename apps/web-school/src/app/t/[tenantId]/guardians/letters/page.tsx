'use client';
import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { Student } from '@homebell/contracts';
import { formatDateTime, labels, pickLanguage, t, type LanguageCode } from '@homebell/copy';
import {
  Banner,
  Button,
  Card,
  ConfirmDialog,
  EmptyState,
  Field,
  LoadingState,
  PageHeader,
  Select,
  Switch,
} from '@homebell/ui-web';
import { messageFor, useApi } from '@homebell/web-core';
import { PrintLetters, type Letter } from '@/components/sign-in-letters';
import { chunks, letterGuardians, useSignInMethod } from '@/lib/sign-in-codes';
import { schoolLanguages } from '@/lib/language';
import { schoolKey, useSchool } from '@/lib/school';
import { LanguageSwitchField } from '@/components/language-switch';

const BATCH = 100; // the most one request may ask for

/** Sign-in letters for the primary guardians of a class (ADR-0021). */
export default function LettersPage() {
  const { tenantId, can, canWrite, membership } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const method = useSignInMethod();
  const allowed = can('school.guardians.sign_in_codes') && can('school.students.read');
  const [classId, setClassId] = useState('');
  const [includeActive, setIncludeActive] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [printing, setPrinting] = useState(false);
  const [request, setRequest] = useState(0);
  // The codes live only on this page: they cannot be shown again after leaving it.
  const [letters, setLetters] = useState<Letter[]>([]);
  const [skipped, setSkipped] = useState(0);
  // Letters go home to guardians: print them in a language the school offers, the school's default first.
  const letterLanguages = schoolLanguages(membership);
  const [letterLang, setLetterLang] = useState<LanguageCode>(() =>
    pickLanguage([membership.defaultLanguage], letterLanguages),
  );

  const classes = useQuery({
    queryKey: schoolKey(tenantId, 'classes'),
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/classes', { params: { path: { tenantId } } })),
    enabled: allowed,
  });
  const students = useQuery({
    queryKey: schoolKey(tenantId, 'students', 'letters', classId),
    queryFn: async () => {
      const all: Student[] = [];
      let cursor: string | undefined;
      do {
        const page = await unwrap(
          client.GET('/v1/t/{tenantId}/students', {
            params: {
              path: { tenantId },
              query: { classId, status: 'active', cursor, limit: 100 },
            },
          }),
        );
        all.push(...page.items);
        cursor = page.nextCursor ?? undefined;
      } while (cursor);
      return all;
    },
    enabled: allowed && !!classId,
    staleTime: 0,
  });
  const people = letterGuardians(students.data ?? [], includeActive);
  const missing = people.filter((p) => !letters.some((l) => l.guardianId === p.guardianId));

  const print = () => {
    setPrinting(true);
    setRequest((n) => n + 1);
  };
  const make = useMutation({
    mutationFn: async () => {
      for (const part of chunks(missing, BATCH)) {
        const r = await unwrap(
          client.POST('/v1/t/{tenantId}/sign-in-codes/batch', {
            params: { path: { tenantId } },
            body: { guardianIds: part.map((p) => p.guardianId) },
          }),
        );
        // In the order of the class list, and kept even if a later part fails.
        const order = part.flatMap((p) => r.items.filter((i) => i.guardianId === p.guardianId));
        setLetters((x) => [...x, ...order]);
        setSkipped((n) => n + r.skipped.length);
      }
    },
    onSuccess: () => print(),
    onSettled: () => {
      setConfirm(false);
      void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'guardian') });
      void students.refetch();
    },
  });

  useEffect(() => {
    if (!letters.length) return;
    const warn = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [letters.length]);

  const clear = () => {
    setLetters([]);
    setSkipped(0);
    setRequest(0);
    setPrinting(false);
    make.reset();
  };
  const className = classes.data?.items.find((c) => c.id === classId)?.name ?? '';
  const header = (
    <PageHeader
      breadcrumbs={[{ label: t('school.letters.guardians'), href: `/t/${tenantId}/guardians` }]}
      title={t('school.letters.signInLetters')}
      description={t('school.letters.printALetterWith')}
    />
  );
  if (!method)
    return (
      <>
        {header}
        <LoadingState rows={3} />
      </>
    );
  if (!allowed || method !== 'school_code')
    return (
      <>
        {header}
        <EmptyState
          title={t('school.letters.lettersAreNotAvailable')}
          description={
            allowed
              ? t('school.letters.guardiansOfThisSchool')
              : t('school.letters.onlySchoolAdminsCan')
          }
        />
      </>
    );
  return (
    <>
      {header}
      <Card className="max-w-2xl">
        <div className="flex flex-col gap-4">
          <Field label={t('school.letters.class')}>
            {(p) => (
              <Select
                {...p}
                value={classId}
                disabled={letters.length > 0 || make.isPending}
                onChange={(e) => setClassId(e.target.value)}
                placeholder={t('school.letters.chooseAClass')}
                options={(classes.data?.items ?? []).map((c) => ({ value: c.id, label: c.name }))}
              />
            )}
          </Field>
          <LanguageSwitchField
            label={t('school.letters.language')}
            hint={t('school.letters.languageHint')}
            codes={letterLanguages}
            value={letterLang}
            onChange={setLetterLang}
            disabled={make.isPending}
          />
          <Switch
            label={t('school.letters.alsoGuardiansWhoAlready')}
            description={t('school.letters.theyNeedALetter')}
            checked={includeActive}
            disabled={letters.length > 0 || make.isPending}
            onChange={setIncludeActive}
          />
          {classes.error && <Banner tone="danger">{messageFor(classes.error)}</Banner>}
          {students.error && <Banner tone="danger">{messageFor(students.error)}</Banner>}
          {make.error && (
            <Banner tone="danger">
              {messageFor(make.error)}{' '}
              {letters.length > 0 && t('school.letters.readyRetry', { count: letters.length })}
            </Banner>
          )}
          {classId && students.isPending ? (
            <LoadingState rows={4} />
          ) : classId && students.data && letters.length === 0 ? (
            people.length === 0 ? (
              <p className="text-sm text-text-muted">{t('school.letters.noGuardianInThis')}</p>
            ) : (
              <ul className="max-h-80 overflow-y-auto">
                {people.map((p) => (
                  <li
                    key={p.guardianId}
                    className="flex justify-between gap-3 border-b border-line py-2 text-sm"
                  >
                    <bdi>{p.fullName}</bdi>
                    <span className="text-text-muted">{labels.guardianState[p.state]}</span>
                  </li>
                ))}
              </ul>
            )
          ) : null}
          {letters.length > 0 && (
            <Banner
              tone="success"
              title={t('school.letters.readyTitle', { count: letters.length })}
            >
              {t('school.letters.readyText', {
                date: formatDateTime(letters[0]!.created.signInCode.expiresAt),
              })}
              {skipped > 0 && ` ${t('school.letters.leftOut', { count: skipped })}`}
            </Banner>
          )}
          {letters.length === 0 && skipped > 0 && (
            <Banner tone="warning">{t('school.letters.noLettersWereMade')}</Banner>
          )}
          {canWrite && (
            <div className="flex flex-wrap gap-2">
              {(letters.length === 0 || make.error) && missing.length > 0 && (
                <Button loading={make.isPending} onClick={() => setConfirm(true)}>
                  {t('school.letters.makeN', { count: missing.length })}
                </Button>
              )}
              {letters.length > 0 && (
                <>
                  <Button variant="secondary" loading={printing} onClick={print}>
                    {t('school.letters.print')}
                  </Button>
                  <Button variant="secondary" disabled={make.isPending} onClick={clear}>
                    {t('school.letters.done')}
                  </Button>
                </>
              )}
            </div>
          )}
        </div>
      </Card>
      <ConfirmDialog
        open={confirm}
        onClose={() => setConfirm(false)}
        onConfirm={() => make.mutate()}
        loading={make.isPending}
        title={
          className
            ? t('school.letters.confirmTitleFor', { count: missing.length, class: className })
            : t('school.letters.confirmTitle', { count: missing.length })
        }
        description={t('school.letters.codesAndLettersThese')}
        confirmLabel={t('school.letters.makeLetters')}
      />
      {letters.length > 0 && (
        <PrintLetters
          letters={letters}
          schoolName={membership.tenantName}
          lang={letterLang}
          request={request}
          onPrinted={() => setPrinting(false)}
        />
      )}
    </>
  );
}
