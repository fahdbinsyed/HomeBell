'use client';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useCallback, type ReactNode } from 'react';
import { LinkProvider, type LinkLike } from '@homebell/ui-web';
import { showDraftLanguages } from '@homebell/copy';
import { ApiProvider, DocumentLanguage, type ApiMode } from '@homebell/web-core';
import { LanguageRoot } from '@/lib/language';

const NextLink: LinkLike = ({ href, ...rest }) => <Link href={href} {...rest} />;
const MODE: ApiMode = process.env.NEXT_PUBLIC_HB_API_MODE === 'real' ? 'real' : 'mock';
// Arabic and Tamil are drafts until reviewed (plan 15, decision 5): only mock and development builds offer them.
showDraftLanguages(MODE === 'mock' || process.env.NODE_ENV === 'development');

export function Providers({ children }: { children: ReactNode }) {
  const router = useRouter();
  const onUnauthorized = useCallback(() => router.replace('/login'), [router]);
  return (
    <LinkProvider value={NextLink}>
      <ApiProvider app="school" mode={MODE} onUnauthorized={onUnauthorized}>
        <DocumentLanguage />
        <LanguageRoot>{children}</LanguageRoot>
      </ApiProvider>
    </LinkProvider>
  );
}
