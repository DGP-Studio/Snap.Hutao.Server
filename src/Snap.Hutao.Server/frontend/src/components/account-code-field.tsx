'use client';

import { useTranslations } from 'next-intl';
import type { useAccountCode } from '@/lib/account-code';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

export function CodeInput({ id, label }: { id: string; label: string }) {
  return <div className="field">
    <Label htmlFor={id}>{label}</Label>
    <Input id={id} name={id} inputMode="numeric" autoComplete="one-time-code" minLength={8} maxLength={8} pattern="[0-9]{8}" required />
  </div>;
}

export function PasswordInputs() {
  const t = useTranslations('credentials');
  return <>
    <div className="field">
      <Label htmlFor="new-password">{t('newPassword')}</Label>
      <Input id="new-password" name="new-password" type="password" autoComplete="new-password" minLength={8} maxLength={1024} required />
    </div>
    <div className="field">
      <Label htmlFor="confirm-password">{t('confirmPassword')}</Label>
      <Input id="confirm-password" name="confirm-password" type="password" autoComplete="new-password" minLength={8} maxLength={1024} required />
    </div>
  </>;
}

export function SendCodeButton({ code, send, disabled }: {
  code: ReturnType<typeof useAccountCode>;
  send: () => void;
  disabled?: boolean;
}) {
  const t = useTranslations('credentials');
  return <div className="grid justify-items-start gap-2">
    <Button type="button" variant="outline" disabled={disabled || code.sending || code.remaining > 0} onClick={send}>
      {code.sending && <ActionProgress />}
      {code.remaining ? t('resendCountdown', { seconds: code.remaining }) : t(code.requestId ? 'resendCode' : 'sendCode')}
    </Button>
    <PortalErrorNotice code={code.error} persistent />
  </div>;
}
