'use client';

import Link from 'next/link';
import Image from 'next/image';
import { useSearchParams } from 'next/navigation';
import { useLocale, useTranslations } from 'next-intl';
import { ArrowRight, LockKeyhole } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Separator } from '@/components/ui/separator';
import { accountDestination } from '@/i18n/routing';
import { errorKey, portalJson, web, type Session } from '@/lib/portal';
import { loadTurnstile } from '@/lib/turnstile';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

type Verification = { status: 'loading' | 'pending' | 'disabled' | 'failed' }
  | { status: 'verified'; token: string };
type TurnstileConfig = { data: { Required?: boolean; Enabled: boolean; SiteKey?: string } };

export function LoginPanel() {
  const t = useTranslations('login');
  const common = useTranslations('common');
  const locale = useLocale();
  const query = useSearchParams();
  const destination = accountDestination(query.get('returnTo'));
  const [session, setSession] = useState<Session | null>();
  const [pending, setPending] = useState<'password' | 'github'>();
  const [error, setError] = useState<string>();
  const [verification, setVerification] = useState<Verification>({ status: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const locked = useRef(false);
  const widgetTarget = useRef<HTMLDivElement>(null);
  const isAnonymous = session === null;
  const canSubmitPassword = verification.status === 'disabled' || verification.status === 'verified';
  const oauth = query.get('oauth');
  const oauthError = oauth === 'cancelled' ? 'oauthCancelled'
    : oauth === 'expired' ? 'oauthExpired'
    : oauth === 'failed' ? 'oauthFailed'
    : oauth === 'rateLimited' ? 'rateLimited' : undefined;

  useEffect(() => {
    let current = true;
    portalJson<Session>(web + '/auth/session').then(
      (value) => { if (current) setSession(value); },
      () => { if (current) setSession(null); },
    );
    return () => { current = false; };
  }, []);

  useEffect(() => {
    if (!isAnonymous) return;
    let current = true;
    let remove: (() => void) | undefined;
    function fail() {
      if (current) setVerification({ status: 'failed' });
    }

    async function initialize() {
      try {
        const { data } = await portalJson<TurnstileConfig>('/Turnstile/Config');
        if (!current) return;
        if (data.Required === false) {
          setVerification({ status: 'disabled' });
          return;
        }
        if (!data.Enabled || !data.SiteKey) {
          fail();
          return;
        }

        const api = await loadTurnstile();
        if (!current || !widgetTarget.current) return;
        setVerification({ status: 'pending' });
        const widget = api.render(widgetTarget.current, {
          sitekey: data.SiteKey,
          action: 'web_login',
          appearance: 'interaction-only',
          theme: 'auto',
          language: locale,
          callback: (token) => { if (current) setVerification({ status: 'verified', token }); },
          'error-callback': fail,
          'timeout-callback': fail,
          'expired-callback': () => {
            if (!current) return;
            setVerification({ status: 'pending' });
            api.reset(widget);
          },
        });
        remove = () => api.remove(widget);
      } catch {
        fail();
      }
    }

    void initialize();
    return () => { current = false; remove?.(); };
  }, [attempt, isAnonymous, locale]);

  function refreshVerification() {
    setVerification({ status: 'loading' });
    setAttempt((current) => current + 1);
  }

  async function signIn(mode: 'password' | 'github', form?: FormData) {
    if (locked.current || (mode === 'password' && !canSubmitPassword)) return;
    locked.current = true;
    setPending(mode);
    setError(undefined);
    const TurnstileToken = mode === 'password' && verification.status === 'verified' ? verification.token : undefined;
    try {
      if (mode === 'github') {
        const { url } = await portalJson<{ url: string }>(web + '/auth/github', 'POST', {
          ReturnTo: destination, TurnstileToken,
        });
        window.location.assign(url);
      } else {
        await portalJson(web + '/auth/login', 'POST', {
          UserName: String(form?.get('email') ?? '').trim(),
          Password: form?.get('password'),
          TurnstileToken,
        });
        window.location.assign(destination);
      }
    } catch (failure) {
      setError(errorKey(failure));
      if (mode === 'password') refreshVerification();
      setPending(undefined);
      locked.current = false;
    }
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    void signIn('password', new FormData(event.currentTarget));
  }

  return (
    <Card className="login-card" id="login">
      <CardHeader>
        <div className="login-mark"><LockKeyhole size={20} /></div>
        <CardTitle><h2>{t('title')}</h2></CardTitle>
      </CardHeader>
      <CardContent className="stack">
        <PortalErrorNotice code={error ?? (pending ? undefined : oauthError)} />
        {session ? (
          <Button asChild className="w-full">
            <Link href={destination}>{t('openAccount')} <ArrowRight /></Link>
          </Button>
        ) : (
          <>
            <form method="post" onSubmit={submit} className="stack" aria-busy={pending === 'password'}>
              <div className="field">
                <Label htmlFor="email">{t('email')}</Label>
                <Input id="email" name="email" type="email" required maxLength={254} autoComplete="username" disabled={!!pending} />
              </div>
              <div className="field">
                <Label htmlFor="password">{t('password')}</Label>
                <Input id="password" name="password" type="password" required maxLength={1024} autoComplete="current-password" disabled={!!pending} />
              </div>
              <div className="verification" hidden={verification.status === 'disabled'}>
                <div ref={widgetTarget} aria-label={t('captcha')} />
                {(verification.status === 'loading' || verification.status === 'pending') && (
                  <p className="form-help" role="status">{t(verification.status === 'loading' ? 'captchaLoading' : 'captchaPending')}</p>
                )}
                {verification.status === 'failed' && <div className="stack">
                  <PortalErrorNotice code="captchaUnavailable" persistent />
                  <Button type="button" variant="outline" className="self-start" onClick={refreshVerification}>{common('retry')}</Button>
                </div>}
              </div>
              <Button type="submit" className="w-full" disabled={!!pending || !canSubmitPassword}>
                {pending === 'password' ? <ActionProgress /> : <ArrowRight />} {t('submit')}
              </Button>
            </form>
            <div className="login-divider"><Separator /><span>{t('or')}</span><Separator /></div>
            <Button type="button" variant="outline" className="w-full" disabled={!!pending} onClick={() => void signIn('github')}>
              {pending === 'github' ? <ActionProgress /> : <Image className="github-mark" src="/github-mark.svg" alt="" width={18} height={18} />} {t('github')}
            </Button>
            <p className="form-help">{t('help')}</p>
          </>
        )}
      </CardContent>
    </Card>
  );
}
