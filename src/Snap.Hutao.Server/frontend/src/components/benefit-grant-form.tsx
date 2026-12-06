'use client';

import { useFormatter, useTranslations } from 'next-intl';
import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import { PageHeading, useAccount } from '@/components/account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from '@/components/portal-feedback';
import { AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table';
import { errorKey, PortalError, portalJson, web } from '@/lib/portal';

type Benefit = 'gachaLog' | 'cdn';
type Grant = { service: Benefit; days: number };
type PendingGrant = Grant & { operationId: string };
type Receipt = { operationId: string; affectedUsers: number };
type GrantHistoryEntry = Receipt & Grant & { createdAt: number };

const maxDays = 2147483647;

function readPending(key: string): PendingGrant | undefined {
  try {
    const grant = JSON.parse(window.localStorage.getItem(key) ?? 'null') as PendingGrant | null;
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
    if (!finished) window.localStorage.setItem(key, JSON.stringify(grant));
    else if (readPending(key)?.operationId === grant.operationId) window.localStorage.removeItem(key);
  } catch {
    // Keep the pending operation in component state when storage is unavailable.
  }
}

type BenefitGrantFormProps = {
  userId?: number;
  disabled?: boolean;
  onGranted?: () => void;
  onBusyChange?: (busy: boolean) => void;
};

export function BenefitGrantForm(props: BenefitGrantFormProps) {
  const maintainerId = useAccount().userId;
  return <GrantForm key={maintainerId + ':' + (props.userId ?? 'all')} maintainerId={maintainerId} {...props} />;
}

function GrantForm({ maintainerId, userId, disabled, onGranted, onBusyChange }: BenefitGrantFormProps & { maintainerId: number }) {
  const t = useTranslations('benefitGrants');
  const common = useTranslations('common');
  const id = useId();
  const allUsers = userId === undefined;
  const endpoint = web + '/maintenance/' + (allUsers ? 'user-activity' : 'users/' + userId) + '/benefit-grants';
  const storageKey = 'hutao-pending-grant:' + maintainerId + ':' + (userId ?? 'all');
  const [pending, setPending] = useState(() => readPending(storageKey));
  const [service, setService] = useState<Benefit>();
  const [days, setDays] = useState('');
  const [confirmation, setConfirmation] = useState<Grant>();
  const [error, setError] = useState<string>();
  const [affected, setAffected] = useState<number>();
  const [history, setHistory] = useState<GrantHistoryEntry[]>([]);
  const [historyError, setHistoryError] = useState(false);
  const [historyAttempt, setHistoryAttempt] = useState(0);
  const [busy, setBusy] = useState(false);
  const submitting = useRef(false);
  const submitButton = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    function restore(event: StorageEvent) {
      if ((event.key === storageKey || event.key === null) && !submitting.current) {
        setPending(readPending(storageKey));
      }
    }
    window.addEventListener('storage', restore);
    return () => window.removeEventListener('storage', restore);
  }, [storageKey]);

  useEffect(() => {
    const controller = new AbortController();
    void portalJson<GrantHistoryEntry[]>(endpoint, 'GET', undefined, controller.signal).then(
      (entries) => {
        if (controller.signal.aborted) return;
        setHistory(entries);
        setHistoryError(false);
      },
      () => { if (!controller.signal.aborted) setHistoryError(true); },
    );
    return () => controller.abort();
  }, [endpoint, historyAttempt]);

  function updatePending(grant: PendingGrant, finished = false) {
    persistPending(storageKey, grant, finished);
    setPending(finished ? undefined : grant);
  }

  async function grant(request: Grant | PendingGrant) {
    if (submitting.current || disabled) return;
    const saved = readPending(storageKey);
    if (saved && (!('operationId' in request) || saved.operationId !== request.operationId)) {
      setPending(saved);
      setConfirmation(undefined);
      return;
    }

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
      setHistoryAttempt((attempt) => attempt + 1);
      onGranted?.();
    } catch (failure) {
      setError(errorKey(failure));
      if (failure instanceof PortalError && ['invalidRequest', 'notFound', 'grantOperationConflict'].includes(failure.code ?? '')) {
        setService(submission.service);
        setDays(String(submission.days));
        updatePending(submission, true);
      } else {
        setHistoryAttempt((attempt) => attempt + 1);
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
    {history.length > 0 && <RecentGrants entries={history} allUsers={allUsers} />}
    {historyError && <div className="flex flex-wrap items-center gap-2">
      <p role="status">{t('historyFailed')}</p>
      <Button type="button" variant="outline" size="sm" onClick={() => setHistoryAttempt((attempt) => attempt + 1)}>{common('retry')}</Button>
    </div>}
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

function RecentGrants({ entries, allUsers }: { entries: GrantHistoryEntry[]; allUsers: boolean }) {
  const t = useTranslations('benefitGrants');
  const format = useFormatter();
  return <details open className="rounded-md border px-3 py-2">
    <summary className="cursor-pointer font-medium">{t('recent')}</summary>
    <Table>
      <TableHeader><TableRow>
        <TableHead>{t('grantedAt')}</TableHead><TableHead>{t('benefit')}</TableHead><TableHead>{t('days')}</TableHead>
        {allUsers && <TableHead>{t('recipients')}</TableHead>}
      </TableRow></TableHeader>
      <TableBody>{entries.map((entry) => <TableRow key={entry.operationId}>
        <TableCell>{format.dateTime(new Date(entry.createdAt * 1000), { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' })} UTC</TableCell>
        <TableCell>{t(entry.service)}</TableCell>
        <TableCell>{entry.days}</TableCell>
        {allUsers && <TableCell>{entry.affectedUsers}</TableCell>}
      </TableRow>)}</TableBody>
    </Table>
  </details>;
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
