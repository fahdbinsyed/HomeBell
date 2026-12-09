'use client';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { useApi } from '@homebell/web-core';
import { schoolKey, useSchool } from './school';

/** Counts for page headers. Undefined for roles that cannot read the overview, or if it fails. */
export function useOverviewCounts() {
  const { tenantId, can } = useSchool();
  const { client } = useApi();
  return useQuery({
    queryKey: schoolKey(tenantId, 'overview', 'counts'),
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/overview', { params: { path: { tenantId } } })),
    enabled: can('school.queue.read'),
  }).data;
}

/** "12 active · 1 on hold", leaving out zero parts after the first. Each part is its count and its text (with the count). */
export const countLine = (parts: Array<[number, string]>) =>
  parts
    .filter(([n], i) => i === 0 || n > 0)
    .map(([, text]) => text)
    .join(' · ');
