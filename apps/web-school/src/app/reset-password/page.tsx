'use client';
import { useSearchParams } from 'next/navigation';
import { Suspense } from 'react';
import { Logo } from '@homebell/ui-web';
import { ResetPasswordScreen } from '@homebell/web-core';
import { t } from '@homebell/copy';

function Reset() {
  const token = useSearchParams().get('token') ?? '';
  return <ResetPasswordScreen brand={<Logo product={t('school.brand')} />} token={token} />;
}

export default function Page() {
  return (
    <Suspense>
      <Reset />
    </Suspense>
  );
}
