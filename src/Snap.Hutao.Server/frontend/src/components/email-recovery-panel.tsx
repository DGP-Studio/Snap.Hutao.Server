'use client';

import Link from 'next/link';
import { useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { ActionProgress, PortalErrorNotice } from '@/components/portal-feedback';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson, web } from '@/lib/portal';

export function EmailRecoveryPanel() {
  const t = useTranslations('users');
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [completed, setCompleted] = useState(false);
  const [error, setError] = useState<string>();

  useEffect(() => {
    const code = window.location.hash.slice(1);
    if (!code) return;
    if (input.current && /^[0-9a-f]{64}$/i.test(code)) input.current.value = code;
    window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
  }, []);

  async function confirm(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    setBusy(true);
    setError(undefined);
    try {
      await portalJson(web + '/email-recovery/confirm', 'POST', { code: input.current?.value.trim() });
      setCompleted(true);
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      setBusy(false);
    }
  }

  return <main id="main" className="site-width py-12">
    <Card className="mx-auto max-w-lg">
      <CardHeader><CardTitle><h1>{t('confirmTitle')}</h1></CardTitle></CardHeader>
      <CardContent>
        {completed ? <div className="stack">
          <p role="status">{t('confirmSuccess')}</p>
          <Button asChild><Link href="/">{t('signIn')}</Link></Button>
        </div> : <form className="stack" onSubmit={confirm}>
          <p className="text-muted-foreground">{t('confirmDetail')}</p>
          <div className="stack">
            <Label htmlFor="recovery-code">{t('code')}</Label>
            <Input id="recovery-code" ref={input} required minLength={64} maxLength={64} pattern="[0-9a-fA-F]{64}" autoComplete="off" spellCheck={false} />
          </div>
          <PortalErrorNotice code={error} persistent />
          <Button type="submit" disabled={busy}>{busy && <ActionProgress />}{t('confirm')}</Button>
        </form>}
      </CardContent>
    </Card>
  </main>;
}
