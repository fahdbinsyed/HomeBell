'use client';
import { useState, type FormEvent, type ReactNode } from 'react';
import { useMutation } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { AuthLayout, Banner, Button, Field, Input } from '@homebell/ui-web';
import { useApi } from './api';
import { messageFor } from './api';
import { t } from '@homebell/copy';

/** "Forgot password" screen: always confirms, so it never reveals whether an e-mail has an account. */
export function ForgotPasswordScreen({
  brand,
  loginHref = '/login',
}: {
  brand: ReactNode;
  loginHref?: string;
}) {
  const { client } = useApi();
  const [email, setEmail] = useState('');
  const send = useMutation({
    mutationFn: () =>
      unwrap(client.POST('/v1/auth/staff/password/forgot', { body: { email: email.trim() } })),
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    send.mutate();
  };
  return (
    <AuthLayout
      brand={brand}
      title={t('web.password.resetTitle')}
      subtitle={t('web.password.resetSubtitle')}
    >
      {send.isSuccess ? (
        <div className="flex flex-col gap-4">
          <Banner tone="success">{t('web.password.linkSent', { email: email.trim() })}</Banner>
          <a className="text-sm text-primary underline" href={loginHref}>
            {t('web.password.backToSignIn')}
          </a>
        </div>
      ) : (
        <form onSubmit={submit} className="flex flex-col gap-4">
          {send.error && <Banner tone="danger">{messageFor(send.error)}</Banner>}
          <Field label={t('web.password.workEmail')} required>
            {(f) => (
              <Input
                {...f}
                type="email"
                autoComplete="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
              />
            )}
          </Field>
          <Button type="submit" size="lg" loading={send.isPending} disabled={!email.includes('@')}>
            {t('web.password.sendLink')}
          </Button>
          <a className="text-center text-sm text-text-muted underline" href={loginHref}>
            {t('web.password.backToSignIn')}
          </a>
        </form>
      )}
    </AuthLayout>
  );
}

/** Target of the e-mailed link: /reset-password?token=… */
export function ResetPasswordScreen({
  brand,
  token,
  loginHref = '/login',
}: {
  brand: ReactNode;
  /** The `token` query parameter from the e-mailed link. */
  token: string;
  loginHref?: string;
}) {
  const { client } = useApi();
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const reset = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/auth/staff/password/reset', { body: { token, newPassword: password } }),
      ),
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    reset.mutate();
  };
  const mismatch = confirm.length > 0 && confirm !== password;
  return (
    <AuthLayout brand={brand} title={t('web.password.chooseTitle')}>
      {!token ? (
        <Banner tone="danger">{t('web.password.noToken')}</Banner>
      ) : reset.isSuccess ? (
        <div className="flex flex-col gap-4">
          <Banner tone="success">{t('web.password.changed')}</Banner>
          <a className="text-sm text-primary underline" href={loginHref}>
            {t('web.password.goToSignIn')}
          </a>
        </div>
      ) : (
        <form onSubmit={submit} className="flex flex-col gap-4">
          {reset.error && <Banner tone="danger">{messageFor(reset.error)}</Banner>}
          <Field label={t('web.password.newPassword')} required hint={t('web.password.atLeast12')}>
            {(f) => (
              <Input
                {...f}
                type="password"
                autoComplete="new-password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
              />
            )}
          </Field>
          <Field
            label={t('web.password.repeat')}
            required
            error={mismatch ? t('web.password.mismatch') : undefined}
          >
            {(f) => (
              <Input
                {...f}
                type="password"
                autoComplete="new-password"
                value={confirm}
                onChange={(e) => setConfirm(e.target.value)}
              />
            )}
          </Field>
          <Button
            type="submit"
            size="lg"
            loading={reset.isPending}
            disabled={password.length < 12 || password !== confirm}
          >
            {t('web.password.save')}
          </Button>
        </form>
      )}
    </AuthLayout>
  );
}
