'use client';

import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { ArrowRight, Eye, EyeOff, LockKeyhole } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Separator } from '@/components/ui/separator';
import { accountDestination } from '@/i18n/routing';
import { errorKey, portalJson, web, type Session } from '@/lib/portal';
import { ProviderIcon, providerLabels, providers, useProviders, type Provider } from './oauth-providers';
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
  const [pending, setPending] = useState<'password' | Provider>();
  const [error, setError] = useState<string>();
  const [email, setEmail] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [flipped, setFlipped] = useState(false);
  const [reset, setReset] = useState(false);
  const locked = useRef(false);
  const password = useRef<HTMLInputElement>(null);
  const forgot = useRef<HTMLButtonElement>(null);
  const focusReturn = useRef(false);
  const captcha = usePortalTurnstile('web_login', session === null && !flipped);
  const available = useProviders();
  const methods = providers.filter(provider => available[provider]);
  const oauth = query.get('oauth');
  const updated = query.get('updated');
  const reason = oauth === 'cancelled' ? 'oauthCancelled'
    : oauth === 'expired' ? 'oauthExpired'
    : oauth === 'failed' ? 'oauthFailed'
    : oauth === 'emailRequired' || oauth === 'signInToLink' || oauth === 'registrationClosed' ? oauth : undefined;

  const oauthError = query.get('provider') === 'discord' && reason
    ? 'discord' + reason[0].toUpperCase() + reason.slice(1) : reason;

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
    setShowPassword(false);
    setReset(false);
    captcha.refresh();
    setFlipped(true);
  }

  function returnToLogin(success: boolean) {
    focusReturn.current = true;
    setReset(success);
    setFlipped(false);
  }

  async function signIn(mode: 'password' | Provider, form?: FormData) {
    if (locked.current || (mode === 'password' && !captcha.ready)) return;
    locked.current = true;
    setPending(mode);
    setError(undefined);
    try {
      if (mode !== 'password') {
        const { url } = await portalJson<{ url: string }>(web + '/auth/' + mode, 'POST', { ReturnTo: destination });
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
          <CardHeader className="login-heading">
            <div className="login-mark"><LockKeyhole size={20} /></div>
            <CardTitle><h2>{t('title')}</h2></CardTitle>
          </CardHeader>
          <CardContent className="stack">
            <PortalErrorNotice code={flipped ? undefined : error ?? (pending ? undefined : oauthError)}
              persistent={!error && oauthError === 'discordEmailRequired'} />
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
                      <Button ref={forgot} variant="link" className="forgot-password" type="button" onClick={showReset} disabled={session !== null || !!pending}>
                        {credentials('forgotPassword')}
                      </Button>
                    </div>
                    <div className="relative">
                      <Input ref={password} id="password" name="password" type={showPassword ? 'text' : 'password'} className="pe-12"
                        required maxLength={1024} autoComplete="current-password" disabled={!!pending} />
                      <Button type="button" variant="ghost" size="icon" className="absolute end-0 top-0 text-muted-foreground"
                        disabled={!!pending} aria-label={t(showPassword ? 'hidePassword' : 'showPassword')}
                        onClick={() => setShowPassword(value => !value)}>
                        {showPassword ? <EyeOff /> : <Eye />}
                      </Button>
                    </div>
                  </div>
                  <PortalTurnstile captcha={captcha} />
                  <Button type="submit" className="w-full" disabled={!!pending || !captcha.ready}>
                    {pending === 'password' ? <ActionProgress /> : <ArrowRight />} {t('submit')}
                  </Button>
                </form>
                {methods.length > 0 && <>
                  <div className="login-divider"><Separator /><span>{t('or')}</span><Separator /></div>
                  <div className="login-providers">
                    {methods.map(provider => (
                      <Button key={provider} type="button" variant="outline" disabled={!!pending}
                        aria-label={t(provider)} onClick={() => void signIn(provider)}>
                        {pending === provider ? <ActionProgress /> : <ProviderIcon provider={provider} />}
                        {methods.length > 1 ? providerLabels[provider] : t(provider)}
                      </Button>
                    ))}
                  </div>
                </>}
                <Button asChild variant="link" className="login-register"><Link href={'/register/?returnTo=' + encodeURIComponent(destination)}>{register('title')}</Link></Button>
              </>
            )}
          </CardContent>
        </Card>
        {session === null && <PasswordResetFace active={flipped} email={email} setEmail={setEmail} onBack={returnToLogin} />}
      </div>
    </div>
  );
}
