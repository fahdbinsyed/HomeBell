'use client';
import { useToast } from '@homebell/ui-web';
import { useApi } from '@homebell/web-core';
import { useSchool } from './school';
import { t } from '@homebell/copy';

export function useImportTemplate() {
  const { tenantId } = useSchool();
  const { client } = useApi();
  const toast = useToast();
  return async () => {
    const r = await client.GET('/v1/t/{tenantId}/imports/template', {
      params: { path: { tenantId } },
      parseAs: 'text',
    });
    if (!r.response.ok) return toast(t('school.students.templateFailed'), 'danger');
    const url = URL.createObjectURL(new Blob([r.data as unknown as string], { type: 'text/csv' }));
    Object.assign(document.createElement('a'), {
      href: url,
      download: 'homebell-students-template.csv',
    }).click();
    URL.revokeObjectURL(url);
  };
}
