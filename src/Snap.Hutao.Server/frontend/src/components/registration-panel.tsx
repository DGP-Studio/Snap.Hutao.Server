'use client';

import { ProviderIcon, providers, useProviders, type Provider } from './oauth-providers';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { useLocale, useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { CodeInput, PasswordInputs, SendCodeButton } from '@/components/account-code-field';
import { ActionProgress, PortalErrorNotice } from '@/components/portal-feedback';
import { PortalTurnstile, usePortalTurnstile } from '@/components/portal-turnstile';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { accountDestination, loginPath } from '@/i18n/routing';
import { useAccountCode } from '@/lib/account-code';
import { errorKey, PortalError, portalJson, web } from '@/lib/portal';

const endpoint = web + '/auth/register';

export function RegistrationPanel() {
  const t = useTranslations('registration');
  const c = useTranslations('credentials');
  const locale = useLocale();
  const query = useSearchParams();
  const destination = accountDestination(query.get('returnTo'));
  const available = useProviders();
  const [pending, setPending] = useState<Provider>();
  const [ready, setReady] = useState(false);
  const [email, setEmail] = useState('');
  const input = useRef<HTMLInputElement>(null);
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const lock = useRef(false);
  const code = useAccountCode(endpoint + '/code');
  const canSend = ready && code.remaining === 0;
  const captcha = usePortalTurnstile('web_register', canSend);

  useEffect(() => {
    let active = true;
    async function initialize() {
      try {
        await portalJson(web + '/auth/session');
        if (active) window.location.replace(destination);
      } catch (failure) {
        if (!active) return;
        if (!(failure instanceof PortalError && failure.status === 401)) {
          setError(errorKey(failure));
          return;
        }
        setReady(true);
      }
    }
    void initialize();
    return () => { active = false; };
  }, [destination]);


  async function sendCode() {
    if (!input.current?.reportValidity() || !captcha.ready) return;
    setError(undefined);
    await code.send({ Email: email.trim(), Locale: locale, TurnstileToken: captcha.token });
    captcha.refresh();
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!ready || lock.current || code.sending) return;
    const form = new FormData(event.currentTarget);
    const Verification = code.proof(form, 'register-code');
    if (!Verification) { await sendCode(); return; }
    const Password = form.get('new-password');
    if (Password !== form.get('confirm-password')) { setError('passwordMismatch'); return; }
    lock.current = true;
    setBusy(true);
    setError(undefined);
    try {
      const payload = { Email: email.trim(), Verification };
      await portalJson(endpoint + '/password', 'POST', { ...payload, Password });
      window.location.replace(destination);
    } catch (failure) {
      setError(errorKey(failure));
      lock.current = false;
      setBusy(false);
    }
  }

  return <main id="main" className="site-width py-12">
    <Card className="mx-auto max-w-lg">
      <CardHeader><CardTitle><h1>{t('title')}</h1></CardTitle></CardHeader>
      <CardContent className="stack">
        <form className="stack" method="post" onSubmit={submit} aria-busy={busy || code.sending}>
          <div className="field">
            <Label htmlFor="register-email">{c('loginEmail')}</Label>
            <Input id="register-email" name="email" ref={input} type="email" autoComplete="username" required maxLength={254}
              value={email} disabled={!ready || busy || code.sending} onChange={(event) => { setEmail(event.target.value); code.clear(); setError(undefined); }} />
          </div>
          {canSend && <PortalTurnstile captcha={captcha} />}
          <SendCodeButton code={code} send={() => void sendCode()} disabled={!ready || busy || !captcha.ready || !email.trim()} />
          {code.requestId && <>
            <p className="form-help" role="status">{t('sent')}</p>
            <CodeInput key={code.requestId} id="register-code" label={c('verificationCode')} />
            <PasswordInputs />
            <Button type="submit" disabled={busy || code.sending}>{busy && <ActionProgress />}{t('submit')}</Button>
          </>}
          <PortalErrorNotice code={error} persistent />
        </form>
        {providers.map(provider => available[provider] && <Button key={provider} type="button" variant="outline" disabled={!ready || busy || code.sending} onClick={async () => {
          if (lock.current) return;
          lock.current = true;
          setBusy(true);
          try {
            setPending(provider);
            const { url } = await portalJson<{ url: string }>(web + '/auth/' + provider, 'POST', { ReturnTo: destination });
            window.location.assign(url);
          } catch (failure) {
            setError(errorKey(failure));
            setPending(undefined);
            setBusy(false);
            lock.current = false;
          }
        }}>
          {pending === provider ? <ActionProgress /> : <ProviderIcon provider={provider} />}
          {t(provider === 'github' ? 'continueGithub' : 'continueDiscord')}
        </Button>)}
        <Link className="underline" href={loginPath(destination) + '#login'}>{t('signIn')}</Link>
      </CardContent>
    </Card>
  </main>;
}
