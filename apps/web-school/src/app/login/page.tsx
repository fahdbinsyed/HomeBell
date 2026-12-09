'use client';
import { useRouter } from 'next/navigation';
import { useState, type FormEvent } from 'react';
import { availableLanguages, t, toAsciiDigits, type LanguageCode } from '@homebell/copy';
import { AuthLayout, Banner, Button, Field, Input, Logo } from '@homebell/ui-web';
import { messageFor, useMfaVerify, useStaffLogin } from '@homebell/web-core';
import { LanguageSwitch } from '@/components/language-switch';
import { showLanguage } from '@/lib/language';

export default function SchoolLoginPage() {
  const router = useRouter();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [mfaToken, setMfaToken] = useState<string | null>(null);
  const [code, setCode] = useState('');
  const login = useStaffLogin('school');
  const mfa = useMfaVerify();
  const error = login.error ?? mfa.error;
  const offered = availableLanguages().map((l) => l.code as LanguageCode);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (mfaToken) {
      if (await mfa.mutateAsync({ mfaToken, code: code.trim() }).catch(() => null))
        router.replace('/select');
      return;
    }
    const r = await login.mutateAsync({ email, password }).catch(() => null);
    if (!r) return;
    if (r.status === 'authenticated') router.replace('/select');
    else if (r.status === 'mfa_required') setMfaToken(r.mfaToken);
  };

  return (
    <AuthLayout
      brand={<Logo product={t('school.brand')} />}
      title={mfaToken ? t('school.login.mfaTitle') : t('school.login.title')}
      subtitle={mfaToken ? t('school.login.mfaSubtitle') : t('school.login.subtitle')}
      footer={t('school.login.footer')}
    >
      <form onSubmit={submit} className="flex flex-col gap-4" noValidate>
        <LanguageSwitch codes={offered} onChoose={showLanguage} />
        {error && <Banner tone="danger">{messageFor(error)}</Banner>}
        {mfaToken ? (
          <Field label={t('school.login.authCode')}>
            {(p) => (
              <Input
                {...p}
                inputMode="numeric"
                autoComplete="one-time-code"
                autoFocus
                value={code}
                onChange={(e) => setCode(toAsciiDigits(e.target.value))}
              />
            )}
          </Field>
        ) : (
          <>
            <Field label={t('school.login.email')} required>
              {(p) => (
                <Input
                  {...p}
                  type="email"
                  autoComplete="username"
                  value={email}
                  onChange={(e) => setEmail(e.target.value)}
                />
              )}
            </Field>
            <Field label={t('school.login.password')} required>
              {(p) => (
                <Input
                  {...p}
                  type="password"
                  autoComplete="current-password"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                />
              )}
            </Field>
          </>
        )}
        <Button
          type="submit"
          size="lg"
          loading={login.isPending || mfa.isPending}
          disabled={mfaToken ? code.trim().length < 6 : !email || !password}
        >
          {mfaToken ? t('school.login.verify') : t('school.login.title')}
        </Button>
        {!mfaToken && (
          <a href="/forgot-password" className="text-center text-sm text-text-muted underline">
            {t('school.login.forgot')}
          </a>
        )}
      </form>
    </AuthLayout>
  );
}
