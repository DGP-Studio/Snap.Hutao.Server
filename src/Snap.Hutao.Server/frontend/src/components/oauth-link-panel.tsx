'use client';

import { providerLabels, type Provider } from './oauth-providers';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { PortalErrorNotice } from '@/components/portal-feedback';
import { PortalTurnstile, usePortalTurnstile } from '@/components/portal-turnstile';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Label } from '@/components/ui/label';
import { Input } from '@/components/ui/input';
import { accountDestination, loginPath } from '@/i18n/routing';
import { errorKey, portalJson, web } from '@/lib/portal';

type Pending = { email: string; github?: string; discord?: string; requestId: string };

export function OAuthLinkPanel({ provider }: { provider: Provider }) {
  const endpoint = web + '/auth/' + provider + '/link';
  const name = providerLabels[provider];
  const t = useTranslations('sso');
  const login = useTranslations('login');
  const target = accountDestination(useSearchParams().get('returnTo'));
  const [pending, setPending] = useState<Pending>();
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const lock = useRef(false);
  const captcha = usePortalTurnstile('web_login', !!pending);
  useEffect(() => {
    const abort = new AbortController();
    portalJson<Pending>(endpoint, 'GET', undefined, abort.signal).then(setPending, failure => {
      if (!abort.signal.aborted) setError(errorKey(failure));
    });
    return () => abort.abort();
  }, [endpoint]);

  async function confirm(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!pending || !captcha.ready || lock.current) return;
    lock.current = true;
    setBusy(true);
    const Password = new FormData(event.currentTarget).get('password');
    try {
      const { url } = await portalJson<{ url: string }>(endpoint, 'POST', {
        Password, RequestId: pending.requestId, TurnstileToken: captcha.token,
      });
      window.location.replace(accountDestination(url));
    } catch (failure) {
      const code = errorKey(failure);
      if (code === 'oauthExpired') setPending(undefined);
      setError(code);
      captcha.refresh();
      setBusy(false);
      lock.current = false;
    }
  }

  return <main className="site-width py-12" id="main"><Card className="mx-auto max-w-lg">
    <CardHeader><CardTitle><h1>{t('linkTitle', { provider: name })}</h1></CardTitle></CardHeader>
    <CardContent className="stack">
      {pending && <form method="post" onSubmit={confirm} className="stack">
        <p>{t('linkDetail', { email: pending.email, provider: name, username: pending[provider] ?? '' })}</p>
        <input type="hidden" name="username" autoComplete="username" value={pending.email} />
        <Label htmlFor="passport-password">{login('password')}</Label>
        <Input id="passport-password" name="password" type="password" required maxLength={1024} autoComplete="current-password" />
        <PortalTurnstile captcha={captcha} />
        <Button type="submit" disabled={busy || !captcha.ready}>{t('confirm')}</Button>
      </form>}
      <PortalErrorNotice code={provider === 'discord' && error === 'oauthExpired' ? 'discordOauthExpired' : error} persistent />
      <Link className="underline" href={loginPath(target) + '#login'}>{t('back')}</Link>
    </CardContent>
  </Card></main>;
}
