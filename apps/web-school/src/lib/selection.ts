'use client';
import { useRef } from 'react';
import { usePathname, useRouter, useSearchParams } from 'next/navigation';
import { t } from '@homebell/copy';

/**
 * Row selection for list + side panel screens, kept in the URL (`?selected=`). Below the `lg` breakpoint
 * there is no room for a panel, so a row opens its own page instead.
 */
export function useSelection(detailHref: (id: string) => string) {
  const router = useRouter();
  const pathname = usePathname();
  const selected = useSearchParams().get('selected');
  const dirty = useRef(false);
  return {
    selected,
    setDirty: (v: boolean) => {
      dirty.current = v;
    },
    select: (id: string) => {
      if (id === selected) return;
      if (dirty.current && !window.confirm(t('school.common.discard'))) return;
      dirty.current = false;
      if (window.matchMedia('(min-width: 1024px)').matches)
        router.replace(`${pathname}?selected=${encodeURIComponent(id)}`, { scroll: false });
      else router.push(detailHref(id));
    },
    clear: () => {
      dirty.current = false;
      router.replace(pathname, { scroll: false });
    },
  };
}
