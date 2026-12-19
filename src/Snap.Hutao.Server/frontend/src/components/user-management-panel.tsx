'use client';

import { ArrowLeft, RefreshCw } from 'lucide-react';
import { useFormatter, useTranslations } from 'next-intl';
import { useEffect, useState, type FormEvent } from 'react';
import { PageHeading } from '@/components/account-frame';
import { BenefitGrantForm } from '@/components/benefit-grant-form';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from '@/components/portal-feedback';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table';
import { errorKey, portalJson, web } from '@/lib/portal';

const endpoint = web + '/maintenance/users';
const flags = ['maintainer', 'developer', 'gachaActive', 'cdnActive'] as const;

type User = {
  id: number;
  userName: string | null;
  isMaintainer: boolean;
  isLicensedDeveloper: boolean;
  gachaLogExpireAt: number;
  cdnExpireAt: number;
};

type Page = { items: User[]; total: number; page: number; pageSize: number };
type Search = { page: number; userId?: number; email?: string } & Partial<Record<typeof flags[number], boolean>>;
type RecoveryStatus = 'pending' | 'completed' | 'cancelled' | 'expired' | 'mailFailed';
type HistoryAction = 'desktopOwnerAssigned' | 'developerGranted' | 'developerRevoked' | 'emailRequested' | 'emailResent' | 'emailMailFailed' | 'emailCompleted' | 'emailCancelled';
type Detail = {
  account: User & { revision: string; githubLinked: boolean; discordLinked: boolean };
  recovery: { revision: string; status: RecoveryStatus; expiresAt: number } | null;
  history: { id: number; actorId: number; action: HistoryAction; reason: string; createdAt: number }[];
};

export function UserManagementPanel() {
  const t = useTranslations('users');
  const common = useTranslations('common');
  const [search, setSearch] = useState<Search>({ page: 1 });
  const [filterValues, setFilterValues] = useState<Partial<Record<typeof flags[number], string>>>({});
  const [page, setPage] = useState<Page>();
  const [error, setError] = useState<string>();
  const [selected, setSelected] = useState<number>();

  useEffect(() => {
    if (selected !== undefined) return;
    let current = true;
    void portalJson<Page>(endpoint + '/search', 'POST', search).then(
      (data) => { if (current) setPage(data); },
      (failure) => { if (current) setError(errorKey(failure)); },
    );
    return () => { current = false; };
  }, [search, selected]);

  function load(next: Search) {
    setPage(undefined);
    setError(undefined);
    setSearch(next);
  }

  function filter(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const userId = String(data.get('userId') ?? '');
    const email = String(data.get('email') ?? '').trim();
    const next: Search = { page: 1, userId: userId ? Number(userId) : undefined, email: email || undefined };
    for (const flag of flags) {
      const value = filterValues[flag];
      if (value === 'true' || value === 'false') next[flag] = value === 'true';
    }
    load(next);
  }

  return <>
    <PageHeading title={t('title')} />
    {selected === undefined ? <div className="stack">
      <Card>
        <CardContent>
          <form className="stack" onSubmit={filter}>
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              <div className="grid gap-2"><Label htmlFor="users-id">{t('id')}</Label><Input id="users-id" name="userId" type="number" min={1} max={2147483647} defaultValue={search.userId} /></div>
              <div className="grid gap-2"><Label htmlFor="users-email">{t('email')}</Label><Input id="users-email" name="email" type="search" maxLength={256} defaultValue={search.email} /></div>
              {flags.map((flag) => <div key={flag} className="grid gap-2">
                <Label htmlFor={'users-' + flag}>{t(flag)}</Label>
                <Select value={filterValues[flag] ?? 'all'} onValueChange={(value) => setFilterValues((previous) => ({ ...previous, [flag]: value }))}>
                  <SelectTrigger id={'users-' + flag} className="w-full bg-background"><SelectValue /></SelectTrigger>
                  <SelectContent position="popper" align="start" className="min-w-(--radix-select-trigger-width) rounded-lg">
                    <SelectItem value="all">{t('all')}</SelectItem>
                    <SelectItem value="true">{t('yes')}</SelectItem>
                    <SelectItem value="false">{t('no')}</SelectItem>
                  </SelectContent>
                </Select>
              </div>)}
            </div>
            <div className="flex flex-wrap gap-2">
              <Button type="submit">{t('search')}</Button>
              <Button type="button" variant="outline" onClick={(event) => {
                const form = event.currentTarget.form;
                for (const element of Array.from(form?.elements ?? [])) {
                  if (element instanceof HTMLInputElement) element.value = '';
                }
                setFilterValues({});
                load({ page: 1 });
              }}>{t('reset')}</Button>
            </div>
          </form>
        </CardContent>
      </Card>
      <PortalErrorNotice code={error} persistent />
      {error && <Button variant="outline" onClick={() => load({ ...search })}>{common('retry')}</Button>}
      {!page && !error && <p role="status">{common('loading')}</p>}
      {page && <Card>
        <CardContent className="grid gap-4">
          {page.items.length === 0 ? <p role="status">{t('empty')}</p> : <Table>
            <TableHeader><TableRow>
              <TableHead>{t('id')}</TableHead><TableHead>{t('email')}</TableHead><TableHead>{t('maintainer')}</TableHead><TableHead>{t('developer')}</TableHead><TableHead>{t('details')}</TableHead>
            </TableRow></TableHeader>
            <TableBody>{page.items.map((user) => <TableRow key={user.id}>
              <TableCell>{user.id}</TableCell>
              <TableCell className="whitespace-normal break-all">{user.userName ?? t('unknown')}</TableCell>
              <TableCell><Badge variant={user.isMaintainer ? 'default' : 'outline'}>{t(user.isMaintainer ? 'yes' : 'no')}</Badge></TableCell>
              <TableCell><Badge variant={user.isLicensedDeveloper ? 'default' : 'outline'}>{t(user.isLicensedDeveloper ? 'yes' : 'no')}</Badge></TableCell>
              <TableCell><Button size="sm" variant="outline" aria-label={t('viewUser', { id: user.id })} onClick={() => setSelected(user.id)}>{t('details')}</Button></TableCell>
            </TableRow>)}</TableBody>
          </Table>}
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p role="status">{t('pagination', { total: page.total, page: page.page, pages: Math.max(1, Math.ceil(page.total / page.pageSize)) })}</p>
            <div className="flex flex-wrap items-center gap-2">
              <Button variant="outline" disabled={page.page === 1} onClick={() => load({ ...search, page: page.page - 1 })}>{t('previous')}</Button>
              <form className="flex items-center gap-2" onSubmit={(event) => {
                event.preventDefault();
                const form = new FormData(event.currentTarget);
                const target = Number(form.get('page'));
                const pages = Math.max(1, Math.ceil(page.total / page.pageSize));
                if (Number.isInteger(target) && target >= 1 && target <= pages) load({ ...search, page: target });
              }}>
                <Input aria-label={t('pageNumber')} className="w-20" type="number" name="page" min={1} max={Math.max(1, Math.ceil(page.total / page.pageSize))} defaultValue={page.page} />
                <Button type="submit" variant="outline">{t('goToPage')}</Button>
              </form>
              <Button variant="outline" disabled={page.page * page.pageSize >= page.total} onClick={() => load({ ...search, page: page.page + 1 })}>{t('next')}</Button>
            </div>
          </div>
        </CardContent>
      </Card>}
    </div> : <UserDetails userId={selected} onBack={() => {
      setPage(undefined);
      setError(undefined);
      setSelected(undefined);
    }} />}
  </>;
}

function UserDetails({ userId, onBack }: { userId: number; onBack: () => void }) {
  const t = useTranslations('users');
  const common = useTranslations('common');
  const benefits = useTranslations('benefitGrants');
  const format = useFormatter();
  const url = endpoint + '/' + userId;
  const [detail, setDetail] = useState<Detail>();
  const [loadError, setLoadError] = useState<string>();
  const [actionError, setActionError] = useState<string>();
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let current = true;
    void portalJson<Detail>(url).then(
      (data) => { if (current) setDetail(data); },
      (failure) => { if (current) setLoadError(errorKey(failure)); },
    );
    return () => { current = false; };
  }, [url, attempt]);

  function refresh() {
    setDetail(undefined);
    setLoadError(undefined);
    setAttempt((value) => value + 1);
  }

  async function mutate(path: string, method: 'POST' | 'PUT', payload: object) {
    if (busy) return;
    setBusy(true);
    setSaved(false);
    setActionError(undefined);
    try {
      await portalJson(url + path, method, payload);
      setSaved(true);
      refresh();
    } catch (failure) {
      const code = errorKey(failure);
      setActionError(code);
      if (code === 'conflict' || code === 'recoveryMailFailed') refresh();
    } finally {
      setBusy(false);
    }
  }

  const info = detail?.account;
  const recovery = detail?.recovery;
  const canManageRecovery = recovery && ['pending', 'expired', 'mailFailed'].includes(recovery.status);
  const date = (value: number) => value > 0
    ? format.dateTime(new Date(value * 1000), { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' }) + ' UTC'
    : t('unknown');

  return <div className="stack">
    <div className="flex flex-wrap justify-between gap-2">
      <Button variant="outline" onClick={onBack} disabled={busy}><ArrowLeft />{t('back')}</Button>
      <Button variant="outline" onClick={refresh} disabled={busy}><RefreshCw />{t('refresh')}</Button>
    </div>
    <PortalErrorNotice code={loadError ?? actionError} persistent />
    {saved && <SuccessNotice>{t('saved')}</SuccessNotice>}
    {!detail && !loadError && <p role="status">{common('loading')}</p>}
    {info && detail && <>
      <Card>
        <CardHeader><CardTitle><h2>{info.userName ?? t('unknown')}</h2></CardTitle></CardHeader>
        <CardContent>
          <dl className="service-list">
            <div><dt>{t('id')}</dt><dd>{info.id}</dd></div>
            <div><dt>{t('maintainer')}</dt><dd>{t(info.isMaintainer ? 'yes' : 'no')}</dd></div>
            <div><dt>{t('developer')}</dt><dd>{t(info.isLicensedDeveloper ? 'yes' : 'no')}</dd></div>
            <div><dt>{t('gachaExpiry')}</dt><dd>{date(info.gachaLogExpireAt)}</dd></div>
            <div><dt>{t('cdnExpiry')}</dt><dd>{date(info.cdnExpireAt)}</dd></div>
            <div><dt>{t('discord')}</dt><dd>{t(info.discordLinked ? 'yes' : 'no')}</dd></div>
            <div><dt>{t('github')}</dt><dd>{t(info.githubLinked ? 'yes' : 'no')}</dd></div>
          </dl>
          <section aria-labelledby="user-grant-heading" className="stack mt-6 border-t pt-4">
            <h3 id="user-grant-heading" className="font-semibold">{benefits('title')}</h3>
            <BenefitGrantForm userId={info.id} disabled={busy} onBusyChange={setBusy} onGranted={() => {
              setActionError(undefined);
              setSaved(true);
              refresh();
            }} />
          </section>
        </CardContent>
      </Card>
      <Card>
        <CardHeader><CardTitle><h2>{t('developer')}</h2></CardTitle></CardHeader>
        <CardContent>
          <form className="stack" key={info.revision} onSubmit={(event) => {
            event.preventDefault();
            const reason = String(new FormData(event.currentTarget).get('reason') ?? '').trim();
            if (reason) void mutate('/developer', 'PUT', { enabled: !info.isLicensedDeveloper, revision: info.revision, reason });
          }}>
            {info.isLicensedDeveloper && <p className="text-muted-foreground">{t('revokeDetail')}</p>}
            <div className="grid gap-2"><Label htmlFor="developer-reason">{t('reason')}</Label><Input id="developer-reason" name="reason" maxLength={500} pattern=".*\S.*" required /></div>
            <Button type="submit" variant={info.isLicensedDeveloper ? 'destructive' : 'default'} disabled={busy}>
              {busy && <ActionProgress />}{t(info.isLicensedDeveloper ? 'revoke' : 'grant')}
            </Button>
          </form>
        </CardContent>
      </Card>
      {!info.isMaintainer && info.userName && <Card>
        <CardHeader><CardTitle><h2>{t('recovery')}</h2></CardTitle></CardHeader>
        <CardContent className="grid gap-4">
          {recovery && <p role="status">{t('recoveryStatus', { status: t(recovery.status) })}{recovery.status === 'pending' && ' · ' + date(recovery.expiresAt)}</p>}
          {canManageRecovery && <div className="flex flex-wrap gap-2">
            <Button variant="outline" disabled={busy} onClick={() => void mutate('/email-recovery/resend', 'POST', { revision: recovery.revision })}>{t('resend')}</Button>
            <Button variant="outline" disabled={busy} onClick={() => void mutate('/email-recovery/cancel', 'POST', { revision: recovery.revision })}>{t('cancelRecovery')}</Button>
          </div>}
          {recovery?.status !== 'pending' && <form className="stack" key={recovery?.revision} onSubmit={(event) => {
            event.preventDefault();
            const data = new FormData(event.currentTarget);
            const address = String(data.get('address') ?? '').trim();
            const reason = String(data.get('reason') ?? '').trim();
            if (reason) void mutate('/email-recovery', 'POST', { address, currentAddress: info.userName, reason, revision: recovery?.revision });
          }}>
            <p className="text-muted-foreground">{t('recoveryDetail')}</p>
            <div className="grid gap-2"><Label htmlFor="recovery-address">{t('newEmail')}</Label><Input id="recovery-address" name="address" type="email" maxLength={256} required /></div>
            <div className="grid gap-2"><Label htmlFor="recovery-reason">{t('reason')}</Label><Input id="recovery-reason" name="reason" maxLength={500} pattern=".*\S.*" required /></div>
            <Button type="submit" disabled={busy}>{busy && <ActionProgress />}{t('send')}</Button>
          </form>}
        </CardContent>
      </Card>}
      <Card>
        <CardHeader><CardTitle><h2>{t('history')}</h2></CardTitle></CardHeader>
        <CardContent>
          {detail.history.length === 0 ? <p>{t('noHistory')}</p> : <Table>
            <TableHeader><TableRow><TableHead>{t('time')}</TableHead><TableHead>{t('action')}</TableHead><TableHead>{t('operator')}</TableHead><TableHead>{t('reason')}</TableHead></TableRow></TableHeader>
            <TableBody>{detail.history.map((item) => <TableRow key={item.id}>
              <TableCell>{date(item.createdAt)}</TableCell><TableCell>{t(item.action)}</TableCell><TableCell>{item.actorId}</TableCell><TableCell className="whitespace-normal break-all">{item.reason || t('unknown')}</TableCell>
            </TableRow>)}</TableBody>
          </Table>}
        </CardContent>
      </Card>
    </>}
  </div>;
}
