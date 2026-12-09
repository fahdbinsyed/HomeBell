'use client';
import { Suspense } from 'react';
import { Logo } from '@homebell/ui-web';
import { ForgotPasswordScreen } from '@homebell/web-core';
import { t } from '@homebell/copy';

export default function Page() {
  return (
    <Suspense>
      <ForgotPasswordScreen brand={<Logo product={t('school.brand')} />} />
    </Suspense>
  );
}
