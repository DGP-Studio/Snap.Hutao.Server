'use client';

import { ArrowLeft, KeyRound } from 'lucide-react';
import { useLocale, useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { useAccountCode } from '@/lib/account-code';
import { errorKey, portalJson, web } from '@/lib/portal';
import { CodeInput, PasswordInputs, SendCodeButton } from './account-code-field';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';
import { PortalTurnstile, usePortalTurnstile } from './portal-turnstile';

const endpoint = web + '/auth/password-reset';

export function PasswordResetFace({ active, email, setEmail, onBack }: {
  active: boolean; email: string; setEmail: (email: string) => void; onBack: (success: boolean) => void;
}) {
  const t = useTranslations('credentials');
  const locale = useLocale();
  const emailInput = useRef<HTMLInputElement>(null);
  const form = useRef<HTMLFormElement>(null);
  const saving = useRef(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const code = useAccountCode(endpoint + '/code');
  const canRequestCode = !code.requestId || code.remaining === 0;
  const captcha = usePortalTurnstile('web_password_reset', active && canRequestCode);

  useEffect(() => {
    if (active) emailInput.current?.focus({ preventScroll: true });
  }, [active]);

  async function sendCode() {
    if (!emailInput.current?.reportValidity() || !captcha.ready) return;
    setError(undefined);
    const sent = await code.send({ Email: email.trim(), TurnstileToken: captcha.token, Locale: locale });
    captcha.refresh();
    if (sent) {
      requestAnimationFrame(() => form.current?.querySelector<HTMLInputElement>('#reset-code')?.focus({ preventScroll: true }));
    }
  }

  function goBack(success: boolean) {
    form.current?.reset();
    code.clear();
    captcha.refresh();
    setError(undefined);
    onBack(success);
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (saving.current || code.sending) return;
    const data = new FormData(event.currentTarget);
    const Verification = code.proof(data, 'reset-code');
    if (!Verification) {
      await sendCode();
      return;
    }
    const Password = data.get('new-password');
    if (Password !== data.get('confirm-password')) {
      setError('passwordMismatch');
      return;
    }

    saving.current = true;
    setBusy(true);
    setError(undefined);
    try {
      await portalJson(endpoint, 'POST', { Email: email.trim(), Password, Verification });
      goBack(true);
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  return <Card className="login-card login-face login-face-back" inert={!active} aria-hidden={!active || undefined}>
    <CardHeader>
      <div className="flex items-start justify-between gap-2">
        <div className="login-mark"><KeyRound size={20} /></div>
        <Button type="button" variant="ghost" className="px-2 text-muted-foreground" onClick={() => goBack(false)} disabled={busy || code.sending}>
          <ArrowLeft />{t('backToLogin')}
        </Button>
      </div>
      <CardTitle><h2>{t('resetPassword')}</h2></CardTitle>
    </CardHeader>
    <CardContent>
      <form ref={form} method="post" className="stack" onSubmit={(event) => void submit(event)} aria-busy={busy || code.sending}>
        <div className="field">
          <Label htmlFor="reset-email">{t('loginEmail')}</Label>
          <Input ref={emailInput} id="reset-email" type="email" autoComplete="username" maxLength={254} required value={email}
            disabled={busy || code.sending} onChange={(event) => { setEmail(event.target.value); code.clear(); setError(undefined); }} />
        </div>
        {!code.requestId && <p className="form-help">{t('resetHelp')}</p>}
        {canRequestCode && <PortalTurnstile captcha={captcha} />}
        <SendCodeButton code={code} send={() => void sendCode()} disabled={busy || !captcha.ready || !email.trim()} />
        {code.requestId && <>
          <p className="form-help" role="status">{t('resetCodeSent')}</p>
          <CodeInput key={code.requestId} id="reset-code" label={t('verificationCode')} />
          <PasswordInputs />
        </>}
        <PortalErrorNotice code={error} persistent />
        {code.requestId && <Button type="submit" className="w-full" disabled={busy || code.sending}>
          {busy && <ActionProgress />}{t('resetPassword')}
        </Button>}
      </form>
    </CardContent>
  </Card>;
}
