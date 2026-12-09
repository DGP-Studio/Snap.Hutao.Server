'use client';

import Link from 'next/link';
import Image from 'next/image';
import { useSearchParams } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { ArrowRight, LockKeyhole } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Separator } from '@/components/ui/separator';
import { accountDestination } from '@/i18n/routing';
import { errorKey, portalJson, web, type Session } from '@/lib/portal';
import { PasswordResetFace } from './password-reset-face';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';
import { PortalTurnstile, usePortalTurnstile } from './portal-turnstile';

export function LoginPanel() {
  const t = useTranslations('login');
  const register = useTranslations('registration');
  const credentials = useTranslations('credentials');
  const query = useSearchParams();
  const destination = accountDestination(query.get('returnTo'));
  const [session, setSession] = useState<Session | null>();
  const [pending, setPending] = useState<'password' | 'github'>();
  const [error, setError] = useState<string>();
  const [email, setEmail] = useState('');
  const [flipped, setFlipped] = useState(false);
  const [reset, setReset] = useState(false);
  const locked = useRef(false);
  const password = useRef<HTMLInputElement>(null);
  const forgot = useRef<HTMLButtonElement>(null);
  const focusReturn = useRef(false);
  const captcha = usePortalTurnstile('web_login', session === null && !flipped);
  const oauth = query.get('oauth');
  const updated = query.get('updated');
  const oauthError = oauth === 'cancelled' ? 'oauthCancelled'
    : oauth === 'expired' ? 'oauthExpired'
    : oauth === 'failed' ? 'oauthFailed'
    : oauth === 'emailRequired' || oauth === 'signInToLink' || oauth === 'registrationClosed' ? oauth : undefined;

  useEffect(() => {
    let current = true;
    portalJson<Session>(web + '/auth/session').then(
      (value) => { if (current) setSession(value); },
      () => { if (current) setSession(null); },
    );
    return () => { current = false; };
  }, []);

  useEffect(() => {
    if (flipped || !focusReturn.current) return;
    focusReturn.current = false;
    (reset ? password.current : forgot.current)?.focus({ preventScroll: true });
  }, [flipped, reset]);

  function showReset() {
    if (password.current) password.current.value = '';
    setError(undefined);
    setReset(false);
    captcha.refresh();
    setFlipped(true);
  }

  function returnToLogin(success: boolean) {
    focusReturn.current = true;
    setReset(success);
    setFlipped(false);
  }

  async function signIn(mode: 'password' | 'github', form?: FormData) {
    if (locked.current || (mode === 'password' && !captcha.ready)) return;
    locked.current = true;
    setPending(mode);
    setError(undefined);
    try {
      if (mode === 'github') {
        const { url } = await portalJson<{ url: string }>(web + '/auth/github', 'POST', { ReturnTo: destination });
        window.location.assign(url);
      } else {
        await portalJson(web + '/auth/login', 'POST', {
          UserName: email.trim(), Password: form?.get('password'), TurnstileToken: captcha.token,
        });
        window.location.assign(destination);
      }
    } catch (failure) {
      setError(errorKey(failure));
      if (mode === 'password') captcha.refresh();
      setPending(undefined);
      locked.current = false;
    }
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    void signIn('password', new FormData(event.currentTarget));
  }

  return (
    <div className="login-flip" id="login">
      <div className="login-flip-track" data-flipped={flipped}>
        <Card className="login-card login-face" inert={flipped} aria-hidden={flipped || undefined}>
          <CardHeader>
            <div className="login-mark"><LockKeyhole size={20} /></div>
            <CardTitle><h2>{t('title')}</h2></CardTitle>
          </CardHeader>
          <CardContent className="stack">
            <PortalErrorNotice code={flipped ? undefined : error ?? (pending ? undefined : oauthError)} />
            {session ? (
              <Button asChild className="w-full">
                <Link href={destination}>{t('openAccount')} <ArrowRight /></Link>
              </Button>
            ) : (
              <>
                {(reset || updated === 'email' || updated === 'password') && (
                  <p className="credential-status" role="status">{credentials(updated === 'email' && !reset ? 'emailChanged' : 'passwordChanged')}</p>
                )}
                <form method="post" onSubmit={submit} className="stack" aria-busy={pending === 'password'}>
                  <div className="field">
                    <Label htmlFor="email">{t('email')}</Label>
                    <Input id="email" name="email" type="email" required maxLength={254} autoComplete="username" value={email}
                      onChange={(event) => setEmail(event.target.value)} disabled={!!pending} />
                  </div>
                  <div className="field">
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <Label htmlFor="password">{t('password')}</Label>
                      <Button ref={forgot} variant="link" className="h-auto p-0" type="button" onClick={showReset} disabled={session !== null || !!pending}>
                        {credentials('forgotPassword')}
                      </Button>
                    </div>
                    <Input ref={password} id="password" name="password" type="password" required maxLength={1024} autoComplete="current-password" disabled={!!pending} />
                  </div>
                  <PortalTurnstile captcha={captcha} hideStatus />
                  <Button type="submit" className="w-full" disabled={!!pending || !captcha.ready}>
                    {pending === 'password' ? <ActionProgress /> : <ArrowRight />} {t('submit')}
                  </Button>
                </form>
                <div className="login-divider"><Separator /><span>{t('or')}</span><Separator /></div>
                <Button type="button" variant="outline" className="w-full" disabled={!!pending} onClick={() => void signIn('github')}>
                  {pending === 'github' ? <ActionProgress /> : <Image className="github-mark" src="/github-mark.svg" alt="" width={18} height={18} />} {t('github')}
                </Button>
                <Button asChild variant="link"><Link href={'/register/?returnTo=' + encodeURIComponent(destination)}>{register('title')}</Link></Button>
              </>
            )}
          </CardContent>
        </Card>
        {session === null && <PasswordResetFace active={flipped} email={email} setEmail={setEmail} onBack={returnToLogin} />}
      </div>
    </div>
  );
}
