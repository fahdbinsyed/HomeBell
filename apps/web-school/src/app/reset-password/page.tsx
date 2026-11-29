'use client';
import { useSearchParams } from 'next/navigation';
import { Suspense } from 'react';
import { Logo } from '@homebell/ui-web';
import { ResetPasswordScreen } from '@homebell/web-core';

function Reset() {
  const token = useSearchParams().get('token') ?? '';
  return <ResetPasswordScreen brand={<Logo product="for Schools" />} token={token} />;
}

export default function Page() {
  return (
    <Suspense>
      <Reset />
    </Suspense>
  );
}
