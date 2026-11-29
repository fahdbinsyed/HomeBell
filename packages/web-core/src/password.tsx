'use client';
import { useState, type FormEvent, type ReactNode } from 'react';
import { useMutation } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { AuthLayout, Banner, Button, Field, Input } from '@homebell/ui-web';
import { useApi } from './api';
import { messageFor } from './api';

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
      title="Reset your password"
      subtitle="We'll e-mail you a link to choose a new one."
    >
      {send.isSuccess ? (
        <div className="flex flex-col gap-4">
          <Banner tone="success">
            If an account uses {email.trim()}, a reset link is on its way. It works for 1 hour.
          </Banner>
          <a className="text-sm text-primary underline" href={loginHref}>
            Back to sign in
          </a>
        </div>
      ) : (
        <form onSubmit={submit} className="flex flex-col gap-4">
          {send.error && <Banner tone="danger">{messageFor(send.error)}</Banner>}
          <Field label="Work email" required>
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
            Send reset link
          </Button>
          <a className="text-center text-sm text-text-muted underline" href={loginHref}>
            Back to sign in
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
    <AuthLayout brand={brand} title="Choose a new password">
      {!token ? (
        <Banner tone="danger">This link is missing its reset token. Ask for a new link.</Banner>
      ) : reset.isSuccess ? (
        <div className="flex flex-col gap-4">
          <Banner tone="success">Your password was changed. Sign in with the new password.</Banner>
          <a className="text-sm text-primary underline" href={loginHref}>
            Go to sign in
          </a>
        </div>
      ) : (
        <form onSubmit={submit} className="flex flex-col gap-4">
          {reset.error && <Banner tone="danger">{messageFor(reset.error)}</Banner>}
          <Field label="New password" required hint="At least 12 characters.">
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
            label="Repeat new password"
            required
            error={mismatch ? 'Passwords do not match.' : undefined}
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
            Save new password
          </Button>
        </form>
      )}
    </AuthLayout>
  );
}
