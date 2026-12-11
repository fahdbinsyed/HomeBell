'use client';
import { t } from '@homebell/copy';
import { Logo, NotFoundPage } from '@homebell/ui-web';

export default function NotFound() {
  return <NotFoundPage brand={<Logo product={t('school.brand')} />} />;
}
