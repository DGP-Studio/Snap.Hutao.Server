'use client';

import { useFormatter, useTranslations } from 'next-intl';
import { useRef, useState, type FormEvent } from 'react';
import { ArrowRight } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson, web } from '@/lib/portal';
import { PageHeading, useAccount } from './account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';

type Receipt = { type: number; days: number; expiresAt: string };

export function RedeemPanel() {
  const t = useTranslations('redeem');
  const format = useFormatter();
  const { userName } = useAccount();
  const [code, setCode] = useState('');
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<Receipt>();
  const [error, setError] = useState<string>();
  const locked = useRef(false);

  async function redeem(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (locked.current || !code.trim()) return;
    locked.current = true;
    setBusy(true);
    setError(undefined);
    setResult(undefined);
    try {
      setResult(await portalJson<Receipt>(web + '/account/redeem', 'POST', { Code: code.trim() }));
      setCode('');
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <>
    <PageHeading title={t('title')} description={t('description', { account: userName })} />
    <Card className="form-card">
      <CardContent>
        <form className="stack" onSubmit={redeem} aria-busy={busy}>
          <div className="field">
            <Label htmlFor="redeem-code">{t('code')}</Label>
            <Input id="redeem-code" required maxLength={128} value={code} onChange={(event) => setCode(event.target.value)} disabled={busy} autoComplete="off" spellCheck={false} />
          </div>
          <PortalErrorNotice code={error} />
          {result && <SuccessNotice>{t('success', {
            days: result.days, service: t(result.type === 1 ? 'gacha' : result.type === 2 ? 'cdn' : 'service'),
            expires: format.dateTime(new Date(result.expiresAt), { dateStyle: 'medium', timeStyle: 'short' }),
          })}</SuccessNotice>}
          <Button className="self-start" type="submit" disabled={busy || !code.trim()}>
            {busy ? <ActionProgress /> : <ArrowRight />} {t('submit')}
          </Button>
        </form>
      </CardContent>
    </Card>
  </>;
}
