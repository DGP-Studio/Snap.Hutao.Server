'use client';

import { useTranslations } from 'next-intl';
import { useId, useRef, useState, type FormEvent } from 'react';
import { PageHeading } from '@/components/account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from '@/components/portal-feedback';
import { AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { errorKey, PortalError, portalJson, web } from '@/lib/portal';

type Benefit = 'gachaLog' | 'cdn';
type Grant = { service: Benefit; days: number };
type PendingGrant = Grant & { operationId: string };
type Receipt = { operationId: string; affectedUsers: number };

const maxDays = 2147483647;

function readPending(key: string): PendingGrant | undefined {
  try {
    const grant = JSON.parse(window.sessionStorage.getItem(key) ?? 'null') as PendingGrant | null;
    if (grant && (grant.service === 'gachaLog' || grant.service === 'cdn')
      && Number.isInteger(grant.days) && grant.days > 0 && grant.days <= maxDays
      && typeof grant.operationId === 'string' && /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/.test(grant.operationId)) {
      return grant;
    }
  } catch {
    // A blocked or invalid storage entry is unavailable.
  }
}

function persistPending(key: string, grant: PendingGrant, finished: boolean) {
  try {
    if (!finished) window.sessionStorage.setItem(key, JSON.stringify(grant));
    else if (readPending(key)?.operationId === grant.operationId) window.sessionStorage.removeItem(key);
  } catch {
    // Keep the pending operation in component state when storage is unavailable.
  }
}

export function BenefitGrantForm({ userId, disabled, onGranted, onBusyChange }: {
  userId?: number;
  disabled?: boolean;
  onGranted?: () => void;
  onBusyChange?: (busy: boolean) => void;
}) {
  const t = useTranslations('benefitGrants');
  const common = useTranslations('common');
  const id = useId();
  const allUsers = userId === undefined;
  const endpoint = web + '/maintenance/' + (allUsers ? 'user-activity' : 'users/' + userId) + '/benefit-grants';
  const storageKey = 'hutao-pending-grant:' + endpoint;
  const [pending, setPending] = useState(() => readPending(storageKey));
  const [service, setService] = useState<Benefit>();
  const [days, setDays] = useState('');
  const [confirmation, setConfirmation] = useState<Grant>();
  const [error, setError] = useState<string>();
  const [affected, setAffected] = useState<number>();
  const [busy, setBusy] = useState(false);
  const submitting = useRef(false);
  const submitButton = useRef<HTMLButtonElement>(null);

  function updatePending(grant: PendingGrant, finished = false) {
    persistPending(storageKey, grant, finished);
    setPending(finished ? undefined : grant);
  }

  async function grant(request: Grant | PendingGrant) {
    if (submitting.current || disabled) return;
    const operationId = 'operationId' in request ? request.operationId : crypto.randomUUID?.();
    if (!operationId) {
      setError('unexpected');
      return;
    }

    const submission = { ...request, operationId };
    submitting.current = true;
    setBusy(true);
    onBusyChange?.(true);
    setConfirmation(undefined);
    setAffected(undefined);
    setError(undefined);
    updatePending(submission);
    try {
      const receipt = await portalJson<Receipt>(endpoint, 'POST', submission);
      if (receipt?.operationId !== submission.operationId || !Number.isInteger(receipt.affectedUsers)) {
        throw new Error('Missing grant receipt');
      }

      updatePending(submission, true);
      setAffected(receipt.affectedUsers);
      setService(undefined);
      setDays('');
      onGranted?.();
    } catch (failure) {
      setError(errorKey(failure));
      if (failure instanceof PortalError && ['invalidRequest', 'notFound', 'grantOperationConflict'].includes(failure.code ?? '')) {
        setService(submission.service);
        setDays(String(submission.days));
        updatePending(submission, true);
      }
    } finally {
      submitting.current = false;
      setBusy(false);
      onBusyChange?.(false);
    }
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const count = Number(days);
    if (!service || !Number.isInteger(count) || count <= 0 || count > maxDays) return;
    const request = { service, days: count };
    if (allUsers) setConfirmation(request);
    else void grant(request);
  }

  const success = allUsers && affected !== undefined ? t('completedAll', { count: affected }) : undefined;
  return <div className="stack">
    {pending ? <div className="stack">
      <p role="status">{t('pending', { service: t(pending.service), days: pending.days })}</p>
      <Button type="button" variant="outline" disabled={busy || disabled} onClick={() => void grant(pending)}>
        {busy && <ActionProgress />}{t('retry')}
      </Button>
    </div> : <form className="stack" onSubmit={submit}>
      <div className="grid gap-4 sm:grid-cols-2">
        <div className="grid gap-2">
          <Label htmlFor={id + '-benefit'}>{t('benefit')}</Label>
          <Select value={service ?? ''} onValueChange={(value: Benefit) => setService(value)} required disabled={disabled}>
            <SelectTrigger id={id + '-benefit'} className="w-full bg-background"><SelectValue placeholder={t('selectBenefit')} /></SelectTrigger>
            <SelectContent>
              <SelectItem value="gachaLog">{t('gachaLog')}</SelectItem>
              <SelectItem value="cdn">{t('cdn')}</SelectItem>
            </SelectContent>
          </Select>
        </div>
        <div className="grid gap-2">
          <Label htmlFor={id + '-days'}>{t('days')}</Label>
          <Input id={id + '-days'} type="number" min={1} max={maxDays} step={1} value={days}
            onChange={(event) => setDays(event.currentTarget.value)} required disabled={disabled} />
        </div>
      </div>
      <Button ref={submitButton} type="submit" disabled={busy || disabled || !service}>{t(allUsers ? 'reviewAll' : 'submit')}</Button>
    </form>}
    <PortalErrorNotice code={error} persistent />
    {success && <><p role="status">{success}</p><SuccessNotice>{success}</SuccessNotice></>}
    {allUsers && <AlertDialog open={confirmation !== undefined} onOpenChange={(open) => { if (!open) setConfirmation(undefined); }}>
      <AlertDialogContent onCloseAutoFocus={(event) => {
        event.preventDefault();
        submitButton.current?.focus();
      }}>
        <AlertDialogHeader>
          <AlertDialogTitle>{t('confirmTitle')}</AlertDialogTitle>
          {confirmation && <AlertDialogDescription>{t('confirmAll', {
            service: t(confirmation.service), days: confirmation.days,
          })}</AlertDialogDescription>}
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>{common('cancel')}</AlertDialogCancel>
          <AlertDialogAction disabled={busy} onClick={() => { if (confirmation) void grant(confirmation); }}>{t('confirm')}</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>}
  </div>;
}

export function UserActivityPanel() {
  const t = useTranslations('benefitGrants');
  const account = useTranslations('account');
  return <>
    <PageHeading title={account('userActivity')} />
    <Card>
      <CardHeader><CardTitle><h2>{t('allUsers')}</h2></CardTitle></CardHeader>
      <CardContent><BenefitGrantForm /></CardContent>
    </Card>
  </>;
}
