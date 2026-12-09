'use client';
import { useParams } from 'next/navigation';
import { PageHeader } from '@homebell/ui-web';
import { GuardianDetail } from '@/components/guardian-detail';
import { useSchool } from '@/lib/school';
import { t } from '@homebell/copy';

export default function GuardianDetailPage() {
  const { guardianId } = useParams<{ guardianId: string }>();
  const { tenantId } = useSchool();
  return (
    <>
      <PageHeader
        breadcrumbs={[
          { label: t('school.guardianPage.guardians'), href: `/t/${tenantId}/guardians` },
        ]}
        title={t('school.guardianPage.guardianDetails')}
      />
      <div className="max-w-2xl">
        <GuardianDetail guardianId={guardianId} />
      </div>
    </>
  );
}
