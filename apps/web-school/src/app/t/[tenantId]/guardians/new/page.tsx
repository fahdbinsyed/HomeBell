'use client';
import { useRouter } from 'next/navigation';
import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { relationshipValues, type Relationship, type Student } from '@homebell/contracts';
import { labels, t, toAsciiDigits } from '@homebell/copy';
import {
  Banner,
  Button,
  Card,
  Checkbox,
  Field,
  Input,
  PageHeader,
  Select,
  useToast,
} from '@homebell/ui-web';
import { fieldErrors, messageFor, useApi, usePagedList } from '@homebell/web-core';
import { schoolKey, useSchool } from '@/lib/school';

export default function NewGuardianPage() {
  const { tenantId } = useSchool();
  const { client } = useApi();
  const router = useRouter();
  const qc = useQueryClient();
  const toast = useToast();
  const [fullName, setFullName] = useState('');
  const [phone, setPhone] = useState('');
  const [relationship, setRelationship] = useState<Relationship>('parent');
  const [search, setSearch] = useState('');
  const [picked, setPicked] = useState<Record<string, boolean>>({});
  const students = usePagedList<Student>(
    schoolKey(tenantId, 'students', { q: search, picker: true }),
    (cursor) =>
      unwrap(
        client.GET('/v1/t/{tenantId}/students', {
          params: {
            path: { tenantId },
            query: { q: search || undefined, status: 'active', cursor, limit: 10 },
          },
        }),
      ),
  );
  const ids = Object.keys(picked).filter((k) => picked[k]);
  const create = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/guardians', {
          params: { path: { tenantId } },
          body: {
            fullName: fullName.trim(),
            phone: phone.replace(/[\s()-]/g, ''),
            links: ids.map((studentId) => ({
              studentId,
              relationship,
              isPrimary: !students.items?.find((s) => s.id === studentId)?.primaryGuardian,
            })),
          },
        }),
      ),
    onSuccess: (g) => {
      void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'guardians') });
      toast(t('school.guardianNew.added', { name: g.fullName }));
      router.push(`/t/${tenantId}/guardians/${g.id}`);
    },
  });
  const errs = fieldErrors(create.error);
  return (
    <>
      <PageHeader
        title={t('school.guardianNew.addPrimaryGuardian')}
        breadcrumbs={[
          { label: t('school.guardianNew.guardians'), href: `/t/${tenantId}/guardians` },
          { label: t('school.guardianNew.add') },
        ]}
        description={t('school.guardianNew.useThisWhenA')}
      />
      <div className="flex max-w-3xl flex-col gap-6">
        {create.error && <Banner tone="danger">{messageFor(create.error)}</Banner>}
        <Card title={t('school.guardianNew.guardian')}>
          <div className="grid gap-4 sm:grid-cols-3">
            <Field label={t('school.guardianNew.fullName')} required>
              {(p) => (
                <Input {...p} value={fullName} onChange={(e) => setFullName(e.target.value)} />
              )}
            </Field>
            <Field label={t('school.guardianNew.mobileNumber')} required error={errs.phone}>
              {(p) => (
                <Input
                  {...p}
                  type="tel"
                  value={phone}
                  onChange={(e) => setPhone(toAsciiDigits(e.target.value))}
                  placeholder="+1 555 123 4567"
                />
              )}
            </Field>
            <Field label={t('school.guardianNew.relationship')}>
              {(p) => (
                <Select
                  {...p}
                  value={relationship}
                  onChange={(e) => setRelationship(e.target.value as Relationship)}
                  options={relationshipValues.map((r) => ({
                    value: r,
                    label: labels.relationship[r],
                  }))}
                />
              )}
            </Field>
          </div>
        </Card>
        <Card
          title={t('school.guardianNew.children')}
          description={t('school.guardianNew.selectTheStudentsThis')}
        >
          <Input
            type="search"
            placeholder={t('school.guardianNew.searchStudents')}
            aria-label={t('school.guardianNew.searchStudents')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <ul className="mt-3 flex flex-col gap-2">
            {(students.items ?? []).map((s) => (
              <li key={s.id}>
                <Checkbox
                  label={t('school.guardianNew.studentLine', {
                    name: `${s.firstName} ${s.lastName}`,
                    class: s.className,
                  })}
                  description={
                    s.primaryGuardian
                      ? t('school.guardianNew.hasPrimary', { name: s.primaryGuardian.fullName })
                      : t('school.guardianNew.noPrimary')
                  }
                  checked={!!picked[s.id]}
                  onChange={(e) => setPicked((x) => ({ ...x, [s.id]: e.target.checked }))}
                />
              </li>
            ))}
          </ul>
        </Card>
        <div className="flex gap-2">
          <Button
            loading={create.isPending}
            disabled={!fullName.trim() || phone.length < 8 || ids.length === 0}
            onClick={() => create.mutate()}
          >
            {t('school.guardianNew.addGuardian')}
          </Button>
          <Button variant="secondary" onClick={() => router.back()}>
            {t('school.guardianNew.cancel')}
          </Button>
        </div>
      </div>
    </>
  );
}
