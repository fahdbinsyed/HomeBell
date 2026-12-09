'use client';
import { useParams, useRouter } from 'next/navigation';
import { PageHeader } from '@homebell/ui-web';
import { StudentEditor } from '@/components/student-editor';
import { useSchool } from '@/lib/school';
import { t } from '@homebell/copy';

export default function StudentDetailPage() {
  const { studentId } = useParams<{ studentId: string }>();
  const { tenantId } = useSchool();
  const router = useRouter();
  const list = `/t/${tenantId}/students`;
  return (
    <>
      <PageHeader
        breadcrumbs={[{ label: t('school.studentPage.students'), href: list }]}
        title={t('school.studentPage.studentDetails')}
      />
      <div className="max-w-2xl">
        <StudentEditor studentId={studentId} onClose={() => router.push(list)} />
      </div>
    </>
  );
}
