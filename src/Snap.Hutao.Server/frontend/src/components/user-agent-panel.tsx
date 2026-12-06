'use client';

import { useTranslations } from 'next-intl';
import { ClipboardList, Pencil, Plus, Search, Trash2 } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Checkbox } from '@/components/ui/checkbox';
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Skeleton } from '@/components/ui/skeleton';
import { Switch } from '@/components/ui/switch';
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table';
import { errorKey, PortalError, portalJson, ua } from '@/lib/portal';
import { PageHeading } from './account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';

type Mode = 'Any' | 'GreaterThan' | 'Range';
type Rule = {
  Id?: string; ClientName: string; Mode: Mode; MinimumVersion?: string; MaximumVersion?: string;
  IncludeMinimum: boolean; IncludeMaximum: boolean;
};
type Endpoint = { id: string; enabled: boolean; desktopBranchOnly: boolean };
type Policy = { enabled: boolean; revision: string; rules: Rule[]; endpoints: Endpoint[] };

const modes: Mode[] = ['Any', 'GreaterThan', 'Range'];
const emptyRule: Rule = { ClientName: '', Mode: 'Any', IncludeMinimum: true, IncludeMaximum: true };

export function UserAgentPanel() {
  const t = useTranslations('maintenance');
  const common = useTranslations('common');
  const [policy, setPolicy] = useState<Policy>();
  const [attempt, setAttempt] = useState(0);
  const [search, setSearch] = useState('');
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState<string>();
  const [modalError, setModalError] = useState<string>();
  const [draft, setDraft] = useState<Rule>();
  const [deleting, setDeleting] = useState<Rule>();
  const locked = useRef(false);

  useEffect(() => {
    let current = true;
    portalJson<Policy>(ua).then(
      (value) => { if (current) setPolicy(value); },
      (failure) => { if (current) setError(errorKey(failure)); },
    );
    return () => { current = false; };
  }, [attempt]);

  function begin(rule?: Rule) {
    setModalError(undefined);
    setDraft(rule ?? emptyRule);
  }

  async function mutate(path: string, method: string, body?: object, inDialog = false) {
    if (locked.current) return;
    locked.current = true;
    setBusy(true);
    setSaved(false);
    setError(undefined);
    setModalError(undefined);
    try {
      await portalJson(ua + path, method, body);
      setDraft(undefined);
      setDeleting(undefined);
      try {
        setPolicy(await portalJson<Policy>(ua));
        setSaved(true);
      } catch (reloadFailure) {
        setPolicy(undefined);
        setError(errorKey(reloadFailure));
      }
    } catch (failure) {
      const key = errorKey(failure);
      if (failure instanceof PortalError && (key === 'policyConflict' || key === 'conflict')) {
        setDraft(undefined);
        setDeleting(undefined);
        try {
          setPolicy(await portalJson<Policy>(ua));
        } catch (reloadFailure) {
          setPolicy(undefined);
          setError(errorKey(reloadFailure));
          return;
        }
        setError('policyConflict');
      } else if (inDialog) {
        setModalError(key);
      } else {
        setError(key);
      }
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!draft || !policy) return;
    const body = { ...draft, ClientName: draft.ClientName.trim() };
    const route = '/rules' + (draft.Id ? '/' + draft.Id : '') + '?revision=' + encodeURIComponent(policy.revision);
    void mutate(route, draft.Id ? 'PUT' : 'POST', body, true);
  }

  const filtered = policy?.endpoints.filter(({ id }) => id.toLowerCase().includes(search.trim().toLowerCase()));
  return <>
    <PageHeading title={t('title')} description={t('description')} />
    <PortalErrorNotice code={error} />
    {saved && <SuccessNotice>{t('saved')}</SuccessNotice>}
    {!policy ? (
      error ? <Button variant="outline" onClick={() => { setError(undefined); setAttempt(attempt + 1); }}>{common('retry')}</Button>
        : <div className="stack" role="status" aria-label={common('loading')}><Skeleton className="h-24" /><Skeleton className="h-52" /></div>
    ) : <>
      <Card><CardContent className="setting-row">
        <div><Label htmlFor="ua-global">{t('global')}</Label><p>{t('globalDetail')}</p></div>
        <Switch id="ua-global" checked={policy.enabled} disabled={busy}
          onCheckedChange={(Enabled) => void mutate('/settings', 'PUT', { Enabled, Revision: policy.revision })} />
      </CardContent></Card>
      <Card>
        <CardHeader className="list-heading"><CardTitle><h2>{t('rules')}</h2></CardTitle>
          <Button type="button" onClick={() => begin()} disabled={busy}><Plus />{t('add')}</Button>
        </CardHeader>
        <CardContent>
          {!policy.rules.length ? <div className="empty-state"><ClipboardList /><h3>{t('noRules')}</h3><p>{t('noRulesDetail')}</p></div>
            : <Table><TableHeader><TableRow>
              <TableHead>{t('client')}</TableHead><TableHead>{t('condition')}</TableHead><TableHead>{t('actions')}</TableHead>
            </TableRow></TableHeader><TableBody>
              {policy.rules.map((rule) => <TableRow key={rule.Id}>
                <TableCell className="font-medium">{rule.ClientName}</TableCell>
                <TableCell>{rule.Mode === 'Any' ? t('Any') : rule.Mode === 'GreaterThan'
                  ? t('greaterRule', { min: rule.MinimumVersion ?? '' })
                  : t('rangeRule', {
                    min: (rule.IncludeMinimum ? '[' : '(') + rule.MinimumVersion,
                    max: rule.MaximumVersion + (rule.IncludeMaximum ? ']' : ')'),
                  })}</TableCell>
                <TableCell><div className="actions">
                  <Button type="button" variant="ghost" size="icon" onClick={() => begin(rule)} disabled={busy} aria-label={t('editNamed', { name: rule.ClientName })}><Pencil /></Button>
                  <Button type="button" variant="ghost" size="icon" onClick={() => { setModalError(undefined); setDeleting(rule); }} disabled={busy} aria-label={t('deleteNamed', { name: rule.ClientName })}><Trash2 /></Button>
                </div></TableCell>
              </TableRow>)}
            </TableBody></Table>}
        </CardContent>
      </Card>
      <Card>
        <CardHeader><CardTitle><h2>{t('endpoints')}</h2></CardTitle></CardHeader>
        <CardContent className="stack">
          <div className="field endpoint-search"><Label htmlFor="endpoint-search">{t('search')}</Label>
            <div><Search size={17} aria-hidden="true" /><Input id="endpoint-search" value={search} onChange={(event) => setSearch(event.target.value)} /></div>
          </div>
          {filtered?.length ? <ul className="endpoint-list">
            {filtered.map((endpoint) => {
              const id = 'endpoint-' + encodeURIComponent(endpoint.id);
              const labelId = id + '-label';
              return <li key={endpoint.id}>
                <div className="endpoint-label"><code id={labelId}>{endpoint.id}</code>{endpoint.desktopBranchOnly && <Badge variant="secondary">{t('desktopOnly')}</Badge>}</div>
                <Switch id={id} aria-labelledby={labelId} disabled={busy} checked={endpoint.enabled} onCheckedChange={(Enabled) => void mutate('/endpoints', 'PUT', {
                  EndpointId: endpoint.id, Enabled, Revision: policy.revision,
                })} />
              </li>;
            })}
          </ul> : <p className="form-help">{t('noEndpoints')}</p>}
        </CardContent>
      </Card>
      <Dialog open={!!draft} onOpenChange={(open) => { if (!open && !busy) setDraft(undefined); }}>
        {draft && <DialogContent showCloseButton={false}>
          <DialogHeader><DialogTitle>{draft.Id ? t('edit') : t('add')}</DialogTitle><DialogDescription>{t('ruleDetail')}</DialogDescription></DialogHeader>
          <form className="stack" onSubmit={save}>
            <div className="field"><Label htmlFor="client-name">{t('client')}</Label><Input id="client-name" required maxLength={128} value={draft.ClientName} onChange={(event) => setDraft({ ...draft, ClientName: event.target.value })} disabled={busy} /></div>
            <div className="field"><Label htmlFor="version-rule">{t('condition')}</Label>
              <Select disabled={busy} value={draft.Mode} onValueChange={(value: Mode) => setDraft({ ...draft, Mode: value })}>
                <SelectTrigger id="version-rule" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent position="popper">{modes.map((mode) => <SelectItem key={mode} value={mode}>{t(mode)}</SelectItem>)}</SelectContent>
              </Select>
            </div>
            {draft.Mode !== 'Any' && <div className="field">
              <Label htmlFor="lower-version">{t('minimum')}</Label>
              <Input id="lower-version" required value={draft.MinimumVersion ?? ''} onChange={(event) => setDraft({ ...draft, MinimumVersion: event.target.value })} disabled={busy} />
            </div>}
            {draft.Mode === 'Range' && <>
              <Label className="version-check"><Checkbox checked={draft.IncludeMinimum} disabled={busy} onCheckedChange={(checked) => setDraft({ ...draft, IncludeMinimum: checked === true })} />{t('includeMinimum')}</Label>
              <div className="field"><Label htmlFor="upper-version">{t('maximum')}</Label>
                <Input id="upper-version" required value={draft.MaximumVersion ?? ''} onChange={(event) => setDraft({ ...draft, MaximumVersion: event.target.value })} disabled={busy} />
              </div>
              <Label className="version-check"><Checkbox checked={draft.IncludeMaximum} disabled={busy} onCheckedChange={(checked) => setDraft({ ...draft, IncludeMaximum: checked === true })} />{t('includeMaximum')}</Label>
            </>}
            <PortalErrorNotice code={modalError} persistent />
            <DialogFooter><Button type="button" variant="outline" disabled={busy} onClick={() => setDraft(undefined)}>{common('cancel')}</Button>
              <Button type="submit" disabled={busy}>{busy && <ActionProgress />}{t('save')}</Button></DialogFooter>
          </form>
        </DialogContent>}
      </Dialog>
      <AlertDialog open={!!deleting} onOpenChange={(open) => { if (!open && !busy) setDeleting(undefined); }}>
        {deleting && <AlertDialogContent>
          <AlertDialogHeader><AlertDialogTitle>{t('deleteNamed', { name: deleting.ClientName })}</AlertDialogTitle>
            <AlertDialogDescription>{t('deleteDetail')}</AlertDialogDescription></AlertDialogHeader>
          <PortalErrorNotice code={modalError} persistent />
          <AlertDialogFooter><AlertDialogCancel disabled={busy}>{common('cancel')}</AlertDialogCancel>
            <Button type="button" variant="destructive" disabled={busy} onClick={() => void mutate(
              '/rules/' + deleting.Id + '?revision=' + encodeURIComponent(policy.revision), 'DELETE', undefined, true,
            )}>{busy && <ActionProgress />}{t('delete')}</Button></AlertDialogFooter>
        </AlertDialogContent>}
      </AlertDialog>
    </>}
  </>;
}
