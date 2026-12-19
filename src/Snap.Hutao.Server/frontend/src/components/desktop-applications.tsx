'use client';

import { ChevronDown, Monitor, Plus, RefreshCw, UserPlus } from 'lucide-react';
import { useFormatter, useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson, web } from '@/lib/portal';
import { PageHeading } from './account-frame';
import { DesktopIntegrationGuide } from './desktop-integration-guide';
import { DesktopOwnerDialog } from './desktop-owner-dialog';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';
import { ReviewDecisionDialog } from './review-decision-dialog';

const accountPath = web + '/account/desktop-applications';
const maintenancePath = web + '/maintenance/desktop-applications';
const developerPath = web + '/account/developer-applications';

const permissions = [
  ['identity', 'identity'],
  ['profile', 'profile'],
  ['gacha.read', 'gachaRead'],
  ['gacha.upload', 'gachaUpload'],
  ['gacha.delete', 'gachaDelete'],
] as const;

type Grant = { clientId: string; name: string; publisher: string; scope: string };
type AppDetails = Omit<Grant, 'clientId'> & { projectUrl: string; redirectUri: string; clientId?: string | null; kind?: string; currentScope?: string; owner?: string | null };
type App = AppDetails & { clientId: string; ownerId?: number; ownerRevision?: string; disabledAt?: string | null };
type ApplicationRequest = AppDetails & {
  id: string; account?: string | null; createdAt: string;
  status: 'pending' | 'approved' | 'rejected' | 'revoked' | 'disabled';
  rejectionReason?: string | null;
};

function visiblePermissions(scope: string) {
  const values = new Set(scope.split(' '));
  return permissions.filter(([value]) => values.has(value));
}

export function displayedScope(scope: string) {
  return visiblePermissions(scope).map(([value]) => value).join(' ');
}

export function DesktopPermissions({ scope }: { scope: string }) {
  const t = useTranslations('desktopApps');
  return <ul className="list-disc space-y-1 pl-5 text-sm">
    {visiblePermissions(scope).map(([value, label]) => <li key={value}>{t(label)}</li>)}
  </ul>;
}

export function DesktopGrantPanel() {
  const t = useTranslations('desktopApps');
  const common = useTranslations('common');
  const { data: items, error, reload } = useApplicationQuery<Grant[]>(accountPath);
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
  const review = useTranslations('review');
  const common = useTranslations('common');
  const [processed, setProcessed] = useState(false);
  const [page, setPage] = useState(1);
  const registered = useApplicationQuery<App[]>(maintenancePath);
  const query = new URLSearchParams({ processed: String(processed), page: String(page) });
  const requests = useApplicationQuery<{ items: ApplicationRequest[]; hasNext: boolean }>(maintenancePath + '/requests?' + query.toString());
  const [selected, setSelected] = useState<App>();
  const [assigning, setAssigning] = useState<App>();
  const [ownerError, setOwnerError] = useState<string>();
  const [decision, setDecision] = useState<{ request: ApplicationRequest; approve: boolean }>();
  const [reviewError, setReviewError] = useState<string>();
  const registeredHeading = useRef<HTMLHeadingElement>(null);
  const reviewHeading = useRef<HTMLHeadingElement>(null);
  const focusTarget = useRef<HTMLElement>(null);

  function selectQueue(showProcessed: boolean) {
    if (processed === showProcessed) return;
    setReviewError(undefined);
    setProcessed(showProcessed);
    setPage(1);
    requests.reload();
  }

  function goToPage(next: number) {
    setPage(next);
    requests.reload();
  }

  function startReview(request: ApplicationRequest, approve: boolean, trigger: HTMLElement) {
    focusTarget.current = trigger;
    setReviewError(undefined);
    setDecision({ request, approve });
  }

  function reviewed(conflict?: string) {
    focusTarget.current = reviewHeading.current;
    setDecision(undefined);
    setReviewError(conflict);
    goToPage(1);
    registered.reload();
  }

  return <>
    <PageHeading title={t('adminTitle')} />
    <Card>
      <CardHeader><CardTitle><h2 ref={reviewHeading} tabIndex={-1}>{t('applicationReviews')}</h2></CardTitle></CardHeader>
      <CardContent className="stack">
        <div role="group" aria-label={review('filter')} className="flex flex-wrap gap-2">
          <Button variant={processed ? 'outline' : 'default'} aria-pressed={!processed} onClick={() => selectQueue(false)}>{review('pending')}</Button>
          <Button variant={processed ? 'default' : 'outline'} aria-pressed={processed} onClick={() => selectQueue(true)}>{review('processed')}</Button>
        </div>
        <PortalErrorNotice code={reviewError} persistent />
        <PortalErrorNotice code={requests.error} persistent />
        {requests.error && <Button variant="outline" className="self-start" onClick={requests.reload}>{common('retry')}</Button>}
        {!requests.error && !requests.data && <p role="status">{common('loading')}</p>}
        {requests.data?.items.length === 0 && <p className="text-sm text-muted-foreground">{review(processed ? 'emptyProcessed' : 'emptyPending')}</p>}
        {requests.data?.items.map((request) => <ApplicationCard key={request.id} app={{ ...request, owner: request.account }}
          status={request.status} reason={request.rejectionReason}>
          {request.status === 'pending' && <>
            <Button size="sm" onClick={(event) => startReview(request, true, event.currentTarget)}>{review('approve')}</Button>
            <Button size="sm" variant="outline" onClick={(event) => startReview(request, false, event.currentTarget)}>{review('reject')}</Button>
          </>}
        </ApplicationCard>)}
        {(page > 1 || requests.data?.hasNext) && <div className="flex flex-wrap gap-2">
          <Button variant="outline" disabled={page === 1 || !requests.data} onClick={() => goToPage(page - 1)}>{review('previous')}</Button>
          <Button variant="outline" disabled={!requests.data?.hasNext} onClick={() => goToPage(page + 1)}>{review('next')}</Button>
        </div>}
      </CardContent>
    </Card>
    <Card>
      <CardHeader><CardTitle><h2 ref={registeredHeading} tabIndex={-1}>{t('registeredApps')}</h2></CardTitle></CardHeader>
      <CardContent className="stack">
        <PortalErrorNotice code={ownerError} persistent toast={false} />
        <PortalErrorNotice code={registered.error} persistent />
        {registered.error && <Button variant="outline" className="self-start" onClick={registered.reload}>{common('retry')}</Button>}
        {!registered.error && !registered.data && <p role="status">{common('loading')}</p>}
        {registered.data?.length === 0 && <p className="text-sm text-muted-foreground">{t('noApplications')}</p>}
        {registered.data?.map((app) => <ApplicationCard key={app.clientId} app={app} status={app.disabledAt ? 'disabled' : undefined}>
          {app.ownerRevision && !app.disabledAt && !app.ownerId && !app.owner && <Button size="sm" onClick={(event) => {
            focusTarget.current = event.currentTarget;
            setOwnerError(undefined);
            setAssigning(app);
          }}><UserPlus aria-hidden="true" />{t('assignOwner')}</Button>}
          {!app.disabledAt && <Button variant="outline" size="sm" onClick={(event) => {
            focusTarget.current = event.currentTarget;
            setSelected(app);
          }}>{t('disable')}</Button>}
        </ApplicationCard>)}
      </CardContent>
    </Card>
    <DesktopApplicationForm onSaved={registered.reload} />
    {assigning?.ownerRevision && <DesktopOwnerDialog app={assigning} ownerRevision={assigning.ownerRevision} close={() => setAssigning(undefined)}
      restoreFocus={() => (focusTarget.current?.isConnected ? focusTarget.current : registeredHeading.current)?.focus()}
      finish={(error) => {
        focusTarget.current = registeredHeading.current;
        setAssigning(undefined);
        setOwnerError(error);
        registered.reload();
        requests.reload();
      }} />}
    {selected && <ApplicationConfirmation app={selected} kind="disable" close={() => setSelected(undefined)}
      restoreFocus={() => (focusTarget.current?.isConnected ? focusTarget.current : registeredHeading.current)?.focus()}
      onSuccess={() => { focusTarget.current = registeredHeading.current; setSelected(undefined); registered.reload(); requests.reload(); }} />}
    {decision && <ReviewDecisionDialog path={maintenancePath + '/requests/' + decision.request.id + '/review'}
      name={decision.request.name} reviewedScope={displayedScope(decision.request.scope)} approve={decision.approve} onClose={() => setDecision(undefined)} onReviewed={reviewed}
      restoreFocus={() => (focusTarget.current?.isConnected ? focusTarget.current : reviewHeading.current)?.focus()} />}
  </>;
}

export function DeveloperApplications() {
  const t = useTranslations('desktopApps');
  const common = useTranslations('common');
  const { data: items, error, loading, reload } = useApplicationQuery<ApplicationRequest[]>(developerPath, true);
  const applications = items?.filter((app) => app.kind !== 'scopeChange');
  const changes = new Map<string, ApplicationRequest[]>();
  for (const request of items ?? []) {
    if (request.kind !== 'scopeChange' || !request.clientId) continue;
    const history = changes.get(request.clientId);
    if (history) history.push(request);
    else changes.set(request.clientId, [request]);
  }
  const expandForm = applications ? !applications.some((app) => app.status === 'approved' && app.clientId) : Boolean(error);
  const [selected, setSelected] = useState<Grant>();
  const heading = useRef<HTMLHeadingElement>(null);
  const focusTarget = useRef<HTMLElement>(null);

  return <>
    <DesktopApplicationForm developer expandByDefault={expandForm} onSaved={reload} />
    <Card>
      <CardHeader className="flex flex-wrap items-center justify-between gap-2">
        <CardTitle><h2 ref={heading} tabIndex={-1}>{t('myApplications')}</h2></CardTitle>
        <Button type="button" size="sm" variant="outline" onClick={reload} disabled={loading}>
          <RefreshCw />{t('refreshApplications')}
        </Button>
      </CardHeader>
      <CardContent className="stack" aria-busy={loading}>
        <PortalErrorNotice code={error} persistent />
        {!error && !items && <p role="status">{common('loading')}</p>}
        {items?.length === 0 && <p className="text-sm text-muted-foreground">{t('noSubmissions')}</p>}
        {applications?.map((app) => {
          const clientId = app.clientId;
          const currentScope = app.currentScope ?? app.scope;
          return <ApplicationCard key={app.id} app={app} status={app.status} reason={app.rejectionReason}
            scopePanel={clientId && <ApplicationScopes clientId={clientId} currentScope={currentScope}
              enabled={app.status === 'approved'} changes={changes.get(clientId) ?? []} onSaved={reload} />}>
            {app.status === 'approved' && clientId && <>
              <DesktopIntegrationGuide name={app.name} clientId={clientId} redirectUri={app.redirectUri} scope={currentScope} />
              <Button variant="outline" size="sm" onClick={(event) => {
                focusTarget.current = event.currentTarget;
                setSelected({ ...app, clientId });
              }}>{t('disable')}</Button>
            </>}
          </ApplicationCard>;
        })}
      </CardContent>
    </Card>
    {selected && <ApplicationConfirmation app={selected} kind="disable" disablePath={developerPath} close={() => setSelected(undefined)}
      restoreFocus={() => (focusTarget.current?.isConnected ? focusTarget.current : heading.current)?.focus()}
      onSuccess={() => { focusTarget.current = heading.current; setSelected(undefined); reload(); }} />}
  </>;
}

function ApplicationScopes({ clientId, currentScope, enabled, changes, onSaved }: {
  clientId: string; currentScope: string; enabled: boolean; changes: ApplicationRequest[]; onSaved: () => void;
}) {
  const t = useTranslations('desktopApps');
  const review = useTranslations('review');
  const format = useFormatter();
  const pending = changes.find((change) => change.status === 'pending');
  const history = changes.filter((change) => change.status !== 'pending');

  return <div className="min-w-0 basis-full space-y-3 border-t pt-3 text-sm">
    <div className="space-y-1">
      <h4 className="font-medium">{t(enabled ? 'currentScope' : 'permissions')}</h4>
      <DesktopPermissions scope={currentScope} />
    </div>
    {enabled && (pending ? <div className="space-y-2 rounded-md bg-muted p-3">
      <div className="flex flex-wrap items-center gap-2 font-medium">
        {t('additionalScope')} <Badge variant="outline">{review('pending')}</Badge>
      </div>
      <DesktopPermissions scope={pending.scope} />
    </div> : <ScopeChangeForm clientId={clientId} currentScope={currentScope} onSaved={onSaved} />)}
    {history.length > 0 && <details className="group/history" open={history[0].status === 'rejected' && !pending && enabled}>
      <summary className="flex cursor-pointer list-none items-center gap-2 font-medium text-muted-foreground hover:text-foreground [&::-webkit-details-marker]:hidden">
        <ChevronDown aria-hidden="true" className="size-4 -rotate-90 group-open/history:rotate-0" />
        {t('scopeHistory', { count: history.length })}
      </summary>
      <ol className="mt-2 divide-y rounded-md border px-3">
        {history.map((change) => <li key={change.id} className="space-y-2 py-3">
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant="secondary">{change.status === 'disabled' ? t('disabled') : review(change.status)}</Badge>
            <time className="text-xs text-muted-foreground" dateTime={change.createdAt}>
              {format.dateTime(new Date(change.createdAt.slice(0, 10)), { dateStyle: 'medium', timeZone: 'UTC' })}
            </time>
          </div>
          <DesktopPermissions scope={change.scope} />
          {change.rejectionReason && <div className="break-words text-muted-foreground">
            <span className="font-medium">{review('reason')} </span><span className="whitespace-pre-wrap">{change.rejectionReason}</span>
          </div>}
        </li>)}
      </ol>
    </details>}
  </div>;
}

function ScopeChangeForm({ clientId, currentScope, onSaved }: { clientId: string; currentScope: string; onSaved: () => void }) {
  const t = useTranslations('desktopApps');
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string>();
  const submission = useRef<{ scope: string; id: string }>(null);
  const available = permissions.filter(([value]) => !currentScope.split(' ').includes(value));
  if (!available.length) return <p className="text-muted-foreground">{t('allGranted')}</p>;

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const scope = new FormData(event.currentTarget).getAll('scope').join(' ');
    if (!scope) { setError('invalidRequest'); return; }
    if (submission.current?.scope !== scope) submission.current = { scope, id: crypto.randomUUID() };
    setPending(true);
    setError(undefined);
    try {
      await portalJson(developerPath + '/' + clientId + '/scope-requests', 'POST', { SubmissionId: submission.current.id, Scope: scope });
      submission.current = null;
      onSaved();
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      setPending(false);
    }
  }

  return <details className="group/scopes rounded-md border border-primary/25 bg-primary/5 text-sm">
    <summary className="flex min-h-11 cursor-pointer list-none items-center gap-2 rounded-md px-3 py-2.5 font-medium text-primary hover:bg-primary/5 [&::-webkit-details-marker]:hidden">
      <Plus aria-hidden="true" className="size-4" />{t('scopeChange')}
      <ChevronDown aria-hidden="true" className="ml-auto size-4 group-open/scopes:rotate-180" />
    </summary>
    <form onSubmit={submit} className="space-y-3 px-3 pb-3">
      <p className="text-muted-foreground">{t('scopeConsent')}</p>
      <fieldset disabled={pending} className="space-y-2">
        <legend className="sr-only">{t('permissions')}</legend>
        {available.map(([value, label]) => <label key={value} className="flex items-start gap-2">
          <input name="scope" type="checkbox" value={value} />{t(label)}
        </label>)}
      </fieldset>
      <PortalErrorNotice code={error} persistent />
      <Button size="sm" disabled={pending}>{t('request')}</Button>
    </form>
  </details>;
}

function ApplicationCard({ app, status, reason, scopePanel, children }: {
  app: AppDetails; status?: ApplicationRequest['status']; reason?: string | null; scopePanel?: React.ReactNode; children?: React.ReactNode;
}) {
  const t = useTranslations('desktopApps');
  const review = useTranslations('review');

  return <article className="flex flex-wrap items-start justify-between gap-4 rounded-lg border border-border p-4">
    <div className="min-w-0 space-y-2">
      <div className="flex flex-wrap items-center gap-2">
        <h3 className="break-words font-semibold">{app.name}</h3>
        {app.kind === 'scopeChange' && <Badge>{t('scopeChange')}</Badge>}
        {status && <Badge variant="secondary">{status === 'disabled' ? t('disabled') : review(status)}</Badge>}
      </div>
      <p className="break-words text-sm text-muted-foreground">{app.publisher}</p>
      <dl className="grid gap-2 text-sm sm:gap-1 [&_dt]:font-medium [&_dt]:text-muted-foreground sm:[&_dt]:inline sm:[&_dd]:inline [&_code]:text-xs sm:[&_code]:text-sm">
        {app.owner && <div><dt>{t('owner')} </dt><dd className="break-all">{app.owner}</dd></div>}
        {app.clientId && <div><dt>Client ID </dt><dd className="break-all"><code>{app.clientId}</code></dd></div>}
        <div><dt>{t('redirectUri')} </dt><dd className="break-all"><code>{app.redirectUri}</code></dd></div>
        <div><dt>{t('projectUrl')} </dt><dd className="break-all">{app.projectUrl}</dd></div>
        {reason && <div><dt>{review('reason')} </dt><dd className="whitespace-pre-wrap break-words">{reason}</dd></div>}
      </dl>
      {!scopePanel && <DesktopPermissions scope={app.currentScope ?? app.scope} />}
    </div>
    <div className="flex flex-wrap gap-2 empty:hidden [&>button]:min-h-11">{children}</div>
    {scopePanel}
  </article>;
}

function DesktopApplicationForm({ developer = false, expandByDefault = true, onSaved }: {
  developer?: boolean; expandByDefault?: boolean; onSaved: () => void;
}) {
  const t = useTranslations('desktopApps');
  const [formError, setFormError] = useState<string>();
  const callbackError = formError === 'desktopInvalidRedirect' ? formError : undefined;
  const [pending, setPending] = useState(false);
  const [created, setCreated] = useState<string>();
  const busy = useRef(false);
  const submission = useRef<{ id: string; payload: string }>(null);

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

    const details = {
      Name: values.get('name'), Publisher: values.get('publisher'), ProjectUrl: values.get('projectUrl'),
      RedirectUri: values.get('redirectUri'), Scope: scope,
    };
    busy.current = true;
    setPending(true);
    setCreated(undefined);
    setFormError(undefined);
    try {
      if (developer) {
        const payload = JSON.stringify(details);
        if (submission.current?.payload !== payload) submission.current = { id: crypto.randomUUID(), payload };
        await portalJson(developerPath, 'POST', { SubmissionId: submission.current.id, Application: details });
        submission.current = null;
        setCreated(t('submittedForReview'));
      } else {
        const result = await portalJson<{ clientId: string }>(maintenancePath, 'POST', details);
        setCreated(result.clientId);
      }
      form.reset();
      onSaved();
    } catch (failure) {
      setFormError(errorKey(failure));
    } finally {
      busy.current = false;
      setPending(false);
    }
  }

  const content = <CardContent>
    <form onSubmit={register} className="stack" aria-busy={pending}>
      <div className="grid items-start gap-4 sm:grid-cols-2">
        <div className="field"><Label htmlFor="desktop-name">{t('name')}</Label><Input id="desktop-name" name="name" required maxLength={100} disabled={pending} /></div>
        <div className="field"><Label htmlFor="desktop-publisher">{t('publisher')}</Label><Input id="desktop-publisher" name="publisher" required maxLength={100} disabled={pending} /></div>
        <div className="field"><Label htmlFor="desktop-project">{t('projectUrl')}</Label><Input id="desktop-project" name="projectUrl" type="url" required maxLength={512} disabled={pending} /></div>
        <div className="field">
          <Label htmlFor="desktop-callback">{t('redirectUri')}</Label>
          <Input id="desktop-callback" name="redirectUri" type="url" required maxLength={206} placeholder="http://127.0.0.1/hutao/callback"
            aria-describedby={callbackError ? 'desktop-callback-help desktop-callback-error' : 'desktop-callback-help'}
            aria-invalid={callbackError ? true : undefined}
            onChange={() => { if (callbackError) setFormError(undefined); }} disabled={pending} />
          <p id="desktop-callback-help" className="form-help">{t('redirectHelp')}</p>
          {callbackError && <div id="desktop-callback-error"><PortalErrorNotice code={callbackError} persistent /></div>}
        </div>
      </div>
      <fieldset className="space-y-2" disabled={pending}>
        <legend className="mb-2 text-sm font-medium">{t('permissions')}</legend>
        {permissions.map(([value, label]) => <label key={value} className="flex items-center gap-2 text-sm">
          <input type="checkbox" name="scope" value={value} defaultChecked={value === 'identity'} className="size-4 accent-primary" />
          {t(label)}
        </label>)}
      </fieldset>
      <PortalErrorNotice code={callbackError ? undefined : formError} persistent />
      <Button type="submit" className="self-start" disabled={pending}>
        {pending && <ActionProgress />}{t(developer ? 'request' : 'register')}
      </Button>
      {created && <p role="status" className="flex flex-wrap gap-2 break-all text-sm font-medium">
        {developer ? created : <>{t('registeredId')} <code>{created}</code></>}
      </p>}
    </form>
  </CardContent>;

  return developer ? <Card className="py-0">
    <details className="group/application-form" open={expandByDefault}>
      <summary className="cursor-pointer list-none rounded-xl px-6 py-6 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring [&::-webkit-details-marker]:hidden">
        <h2 className="flex items-center justify-between gap-3 font-semibold">
          {t('requestTitle')}
          <ChevronDown aria-hidden="true" className="size-4 shrink-0 group-open/application-form:rotate-180" />
        </h2>
      </summary>
      <div className="pb-6">{content}</div>
    </details>
  </Card> : <Card>
    <CardHeader><CardTitle><h2>{t('registerTitle')}</h2></CardTitle></CardHeader>
    {content}
  </Card>;
}

function useApplicationQuery<T>(endpoint: string, keepDataOnReload = false) {
  const [data, setData] = useState<T>();
  const [error, setError] = useState<string>();
  const [attempt, setAttempt] = useState(0);
  const [loading, setLoading] = useState(true);
  const active = useRef<AbortController>(null);
  useEffect(() => {
    const controller = new AbortController();
    active.current = controller;
    void portalJson<T>(endpoint, 'GET', undefined, controller.signal).then(
      (result) => { if (!controller.signal.aborted) setData(result); },
      (failure: unknown) => { if (!controller.signal.aborted) setError(errorKey(failure)); },
    ).finally(() => { if (!controller.signal.aborted) setLoading(false); });
    return () => controller.abort();
  }, [attempt, endpoint]);

  function reload() {
    active.current?.abort();
    if (!keepDataOnReload) setData(undefined);
    setError(undefined);
    setLoading(true);
    setAttempt((value) => value + 1);
  }

  return { data, error, loading, reload };
}

function ApplicationConfirmation({ app, kind, close, onSuccess, restoreFocus, disablePath = maintenancePath }: {
  app: Grant; kind: 'disable' | 'revoke'; disablePath?: string; close: () => void; onSuccess: () => void; restoreFocus: () => void;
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
      if (kind === 'disable') await portalJson(disablePath + '/' + app.clientId + '/disable', 'POST');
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
