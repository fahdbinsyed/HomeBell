'use client';
import type { ReactNode } from 'react';
import { showDraftLanguages } from '@homebell/copy';
import { ApiProvider, DocumentLanguage, type ApiMode } from '@homebell/web-core';

const MODE: ApiMode = process.env.NEXT_PUBLIC_HB_API_MODE === 'real' ? 'real' : 'mock';
// Unreviewed (draft) languages only in mock and development builds (ADR-0022).
showDraftLanguages(MODE === 'mock' || process.env.NODE_ENV === 'development');

export function Providers({ children }: { children: ReactNode }) {
  return (
    <ApiProvider
      app="display"
      mode={MODE}
      apiBaseUrl={process.env.NEXT_PUBLIC_HB_API_BASE_URL ?? 'http://localhost:5080'}
    >
      <DocumentLanguage />
      {children}
    </ApiProvider>
  );
}
