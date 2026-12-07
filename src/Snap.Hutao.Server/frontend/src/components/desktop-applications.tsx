'use client';

import { Monitor } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson, web } from '@/lib/portal';
import { PageHeading } from './account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';

const accountPath = web + '/account/desktop-applications';
const maintenancePath = web + '/maintenance/desktop-applications';

const permissions = [
  ['identity', 'identity'],
  ['gacha.read', 'gachaRead'],
  ['gacha.upload', 'gachaUpload'],
] as const;

type Grant = { clientId: string; name: string; publisher: string; scope: string };
type App = Grant & { projectUrl: string; redirectUri: string; disabledAt?: string };

export function DesktopPermissions({ scope }: { scope: string }) {
  const t = useTranslations('desktopApps');
  const values = new Set(scope.split(' '));
  return <ul className="list-disc space-y-1 pl-5 text-sm">
    {permissions.filter(([value]) => values.has(value)).map(([value, label]) => <li key={value}>{t(label)}</li>)}
  </ul>;
}

export function DesktopGrantPanel() {
  const t = useTranslations('desktopApps');
  const common = useTranslations('common');
  const { items, error, reload } = useApplications<Grant>(accountPath);
  const [selected, setSelected] = useState<Grant>();
  const [revoked, setRevoked] = useState(false);
  const heading = useRef<HTMLHeadingElement>(null);
  const focusTarget = useRef<HTMLElement>(null);

  return <Card>
    <CardHeader><CardTitle><h2 ref={heading} tabIndex={-1} className="flex items-center gap-2"><Monitor size={19} />{t('authorizedApps')}</h2></CardTitle></CardHeader>
    <CardContent className="stack">
      <PortalErrorNotice code={error} persistent />
      {error && <Button variant="outline" onClick={reload}>{common('retry')}</Button>}
      {!error && !items && <p role="status">{common('loading')}</p>}
      {items?.length === 0 && <p className="text-sm text-muted-foreground">{t('noGrants')}</p>}
      {revoked && <SuccessNotice>{t('revoked')}</SuccessNotice>}
      {items?.map((app) => <div key={app.clientId} className="flex flex-wrap items-start justify-between gap-4 rounded-lg border border-border p-4">
        <div className="min-w-0 space-y-2">
          <h3 className="break-words font-semibold">{app.name}</h3>
          <p className="break-words text-sm text-muted-foreground">{app.publisher}</p>
          <DesktopPermissions scope={app.scope} />
        </div>
        <Button type="button" variant="outline" size="sm" onClick={(event) => {
          focusTarget.current = event.currentTarget;
          setRevoked(false);
          setSelected(app);
        }}>{t('revoke')}</Button>
      </div>)}
      {selected && <ApplicationConfirmation app={selected} kind="revoke" close={() => setSelected(undefined)}
        restoreFocus={() => (focusTarget.current?.isConnected ? focusTarget.current : heading.current)?.focus()}
        onSuccess={() => { focusTarget.current = heading.current; setSelected(undefined); setRevoked(true); reload(); }} />}
    </CardContent>
  </Card>;
}

export function DesktopApplicationAdminPanel() {
  const t = useTranslations('desktopApps');
  const common = useTranslations('common');
  const { items, error, reload } = useApplications<App>(maintenancePath);
  const [formError, setFormError] = useState<string>();
  const [pending, setPending] = useState(false);
  const [created, setCreated] = useState<string>();
  const [selected, setSelected] = useState<App>();
  const busy = useRef(false);
  const heading = useRef<HTMLHeadingElement>(null);
  const focusTarget = useRef<HTMLElement>(null);

  async function register(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy.current) return;
    const form = event.currentTarget;
    const values = new FormData(form);
    const scope = values.getAll('scope').join(' ');
    if (!scope) {
      setFormError('invalidRequest');
      return;
    }

    busy.current = true;
    setPending(true);
    setCreated(undefined);
    setFormError(undefined);
    try {
      const result = await portalJson<{ clientId: string }>(maintenancePath, 'POST', {
        Name: values.get('name'), Publisher: values.get('publisher'), ProjectUrl: values.get('projectUrl'),
        RedirectUri: values.get('redirectUri'), Scope: scope,
      });
      form.reset();
      setCreated(result.clientId);
      reload();
    } catch (failure) {
      setFormError(errorKey(failure));
    } finally {
      busy.current = false;
      setPending(false);
    }
  }

  return <>
    <PageHeading title={t('adminTitle')} />
    <Card>
      <CardHeader><CardTitle><h2>{t('registerTitle')}</h2></CardTitle></CardHeader>
      <CardContent>
        <form onSubmit={register} className="stack" aria-busy={pending}>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="field"><Label htmlFor="desktop-name">{t('name')}</Label><Input id="desktop-name" name="name" required maxLength={100} disabled={pending} /></div>
            <div className="field"><Label htmlFor="desktop-publisher">{t('publisher')}</Label><Input id="desktop-publisher" name="publisher" required maxLength={100} disabled={pending} /></div>
            <div className="field"><Label htmlFor="desktop-project">{t('projectUrl')}</Label><Input id="desktop-project" name="projectUrl" type="url" required maxLength={512} disabled={pending} /></div>
            <div className="field">
              <Label htmlFor="desktop-callback">{t('redirectUri')}</Label>
              <Input id="desktop-callback" name="redirectUri" type="url" required maxLength={200} placeholder="http://127.0.0.1/hutao/callback"
                aria-describedby="desktop-callback-help" disabled={pending} />
              <p id="desktop-callback-help" className="form-help">{t('redirectHelp')}</p>
            </div>
          </div>
          <fieldset className="space-y-2" disabled={pending}>
            <legend className="mb-2 text-sm font-medium">{t('permissions')}</legend>
            {permissions.map(([value, label]) => <label key={value} className="flex items-center gap-2 text-sm">
              <input type="checkbox" name="scope" value={value} defaultChecked={value === 'identity'} className="size-4 accent-primary" />
              {t(label)}
            </label>)}
          </fieldset>
          <PortalErrorNotice code={formError} persistent />
          <Button type="submit" className="self-start" disabled={pending}>{pending && <ActionProgress />}{t('register')}</Button>
          {created && <p role="status" className="flex flex-wrap gap-2 break-all text-sm font-medium">
            {t('registeredId')} <code>{created}</code>
          </p>}
        </form>
      </CardContent>
    </Card>
    <Card>
      <CardHeader><CardTitle><h2 ref={heading} tabIndex={-1}>{t('registeredApps')}</h2></CardTitle></CardHeader>
      <CardContent className="stack">
        <PortalErrorNotice code={error} persistent />
        {error && <Button variant="outline" onClick={reload}>{common('retry')}</Button>}
        {!error && !items && <p role="status">{common('loading')}</p>}
        {items?.length === 0 && <p className="text-sm text-muted-foreground">{t('noApplications')}</p>}
        {items?.map((app) => <div key={app.clientId} className="flex flex-wrap items-start justify-between gap-4 rounded-lg border border-border p-4">
          <div className="min-w-0 space-y-2">
            <div className="flex flex-wrap items-center gap-2"><h3 className="break-words font-semibold">{app.name}</h3>
              {app.disabledAt && <Badge variant="secondary">{t('disabled')}</Badge>}
            </div>
            <p className="break-words text-sm text-muted-foreground">{app.publisher}</p>
            <dl className="grid gap-1 text-sm">
              <div><dt className="inline font-medium">Client ID </dt><dd className="inline break-all"><code>{app.clientId}</code></dd></div>
              <div><dt className="inline font-medium">{t('redirectUri')} </dt><dd className="inline break-all"><code>{app.redirectUri}</code></dd></div>
              <div><dt className="inline font-medium">{t('projectUrl')} </dt><dd className="inline break-all">{app.projectUrl}</dd></div>
            </dl>
            <DesktopPermissions scope={app.scope} />
          </div>
          {!app.disabledAt && <Button variant="outline" size="sm" onClick={(event) => {
            focusTarget.current = event.currentTarget;
            setSelected(app);
          }}>{t('disable')}</Button>}
        </div>)}
      </CardContent>
    </Card>
    {selected && <ApplicationConfirmation app={selected} kind="disable" close={() => setSelected(undefined)}
      restoreFocus={() => (focusTarget.current?.isConnected ? focusTarget.current : heading.current)?.focus()}
      onSuccess={() => { focusTarget.current = heading.current; setSelected(undefined); reload(); }} />}
  </>;
}

function useApplications<T>(endpoint: string) {
  const [items, setItems] = useState<T[]>();
  const [error, setError] = useState<string>();
  const [attempt, setAttempt] = useState(0);
  const active = useRef<AbortController>(null);
  useEffect(() => {
    const controller = new AbortController();
    active.current = controller;
    void portalJson<T[]>(endpoint, 'GET', undefined, controller.signal).then(
      (data) => { if (!controller.signal.aborted) setItems(data); },
      (failure: unknown) => { if (!controller.signal.aborted) setError(errorKey(failure)); },
    );
    return () => controller.abort();
  }, [attempt, endpoint]);

  function reload() {
    active.current?.abort();
    setItems(undefined);
    setError(undefined);
    setAttempt((value) => value + 1);
  }

  return { items, error, reload };
}

function ApplicationConfirmation({ app, kind, close, onSuccess, restoreFocus }: {
  app: Grant; kind: 'disable' | 'revoke'; close: () => void; onSuccess: () => void; restoreFocus: () => void;
}) {
  const common = useTranslations('common');
  const t = useTranslations('desktopApps');
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string>();
  const busy = useRef(false);

  async function confirm() {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    setError(undefined);
    try {
      if (kind === 'disable') await portalJson(maintenancePath + '/' + app.clientId + '/disable', 'POST');
      else await portalJson(accountPath + '/' + app.clientId, 'DELETE');
      onSuccess();
    } catch (failure) {
      setError(errorKey(failure));
      setPending(false);
      busy.current = false;
    }
  }

  return <AlertDialog open onOpenChange={(open) => { if (!open && !pending) close(); }}>
    <AlertDialogContent onCloseAutoFocus={(event) => { event.preventDefault(); restoreFocus(); }}>
      <AlertDialogHeader>
        <AlertDialogTitle>{t(kind === 'disable' ? 'disableTitle' : 'revokeTitle', { name: app.name })}</AlertDialogTitle>
        <AlertDialogDescription>{t(kind === 'disable' ? 'disableDetail' : 'revokeDetail')}</AlertDialogDescription>
      </AlertDialogHeader>
      <PortalErrorNotice code={error} persistent toast={false} />
      <AlertDialogFooter>
        <AlertDialogCancel disabled={pending}>{common('cancel')}</AlertDialogCancel>
        <Button variant="destructive" onClick={() => void confirm()} disabled={pending}>{pending && <ActionProgress />}{t(kind)}</Button>
      </AlertDialogFooter>
    </AlertDialogContent>
  </AlertDialog>;
}
