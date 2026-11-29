'use client';
import { Suspense } from 'react';
import { Logo } from '@homebell/ui-web';
import { ForgotPasswordScreen } from '@homebell/web-core';

export default function Page() {
  return (
    <Suspense>
      <ForgotPasswordScreen brand={<Logo product="for Schools" />} />
    </Suspense>
  );
}
