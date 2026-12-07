'use client';

import { useTranslations } from 'next-intl';
import { useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { errorKey, portalJson, web } from '@/lib/portal';
import { PageHeading } from './account-frame';
import { declarations, projectRoles } from './license-panel';
import { PortalErrorNotice } from './portal-feedback';
import { ReviewDecisionDialog } from './review-decision-dialog';

const path = web + '/maintenance/developer-licenses';

type LicenseApplication = {
  id: string; account: string; applicantName: string | null; githubUsername: string | null; projectUrl: string;
  projectRole: typeof projectRoles[number] | null; legacy: boolean;
  openSourceLicense: boolean; noGameCheating: boolean; resourceCopyright: boolean;
  status: 'pending' | 'approved' | 'rejected' | 'revoked'; rejectionReason: string | null;
};

export function DeveloperLicenseAdmin() {
  const t = useTranslations('license');
  const review = useTranslations('review');
  const common = useTranslations('common');
  const [processed, setProcessed] = useState(false);
  const [cursors, setCursors] = useState<string[]>([]);
  const [attempt, setAttempt] = useState(0);
  const [page, setPage] = useState<{ items: LicenseApplication[]; nextBeforeId: string | null }>();
  const [error, setError] = useState<string>();
  const [reviewError, setReviewError] = useState<string>();
  const [selection, setSelection] = useState<{ application: LicenseApplication; approve: boolean }>();
  const heading = useRef<HTMLHeadingElement>(null);
  const focusTarget = useRef<HTMLElement>(null);
  const active = useRef<AbortController>(null);
  const cursor = cursors.at(-1);

  useEffect(() => {
    const controller = new AbortController();
    active.current = controller;
    const query = new URLSearchParams({ processed: String(processed) });
    if (cursor) query.set('beforeId', cursor);
    void portalJson<NonNullable<typeof page>>(path + '?' + query.toString(), 'GET', undefined, controller.signal).then(
      (result) => { if (!controller.signal.aborted) setPage(result); },
      (failure: unknown) => { if (!controller.signal.aborted) setError(errorKey(failure)); },
    );
    return () => controller.abort();
  }, [cursor, processed, attempt]);

  function resetPage() {
    active.current?.abort();
    setPage(undefined);
    setError(undefined);
  }

  function showProcessed(value: boolean) {
    if (value === processed) return;
    resetPage();
    setReviewError(undefined);
    setCursors([]);
    setProcessed(value);
  }

  function reviewed(conflict?: string) {
    focusTarget.current = heading.current;
    setSelection(undefined);
    setReviewError(conflict);
    resetPage();
    setCursors([]);
    setAttempt((value) => value + 1);
  }

  return <>
    <PageHeading title={t('adminTitle')} />
    <Card><CardContent className="stack">
      <h2 ref={heading} tabIndex={-1} className="sr-only">{t('adminTitle')}</h2>
      <div className="flex flex-wrap gap-2" aria-label={review('filter')}>
        <Button variant={processed ? 'outline' : 'default'} aria-pressed={!processed} onClick={() => showProcessed(false)}>{review('pending')}</Button>
        <Button variant={processed ? 'default' : 'outline'} aria-pressed={processed} onClick={() => showProcessed(true)}>{review('processed')}</Button>
      </div>
      <PortalErrorNotice code={reviewError} persistent />
      <PortalErrorNotice code={error} persistent />
      {error && <Button className="self-start" variant="outline" onClick={() => { resetPage(); setAttempt((value) => value + 1); }}>{common('retry')}</Button>}
      {!error && !page && <p role="status">{common('loading')}</p>}
      {page?.items.length === 0 && <p className="text-sm text-muted-foreground">{review(processed ? 'emptyProcessed' : 'emptyPending')}</p>}
      {page?.items.map((application) => <article key={application.id} className="space-y-4 rounded-lg border border-border p-4">
        <div className="flex flex-wrap items-center gap-2">
          <h3 className="break-all font-semibold">{application.applicantName ?? application.account}</h3>
          <Badge variant="secondary">{review(application.status)}</Badge>
        </div>
        <dl className="grid gap-2 text-sm">
          <div><dt className="text-muted-foreground">{t('account')}</dt><dd className="break-all">{application.account}</dd></div>
          <div><dt className="text-muted-foreground">{t('url')}</dt><dd><ProjectLink url={application.projectUrl} /></dd></div>
          {application.githubUsername && <div><dt className="text-muted-foreground">{t('githubUsername')}</dt>
            <dd><a className="break-all underline" href={'https://github.com/' + encodeURIComponent(application.githubUsername)}
              target="_blank" rel="noreferrer">{application.githubUsername}</a></dd>
          </div>}
          {application.projectRole && <div><dt className="text-muted-foreground">{t('projectRole')}</dt><dd>{t(application.projectRole)}</dd></div>}
          {application.rejectionReason && <div><dt className="text-muted-foreground">{review('reason')}</dt>
            <dd className="whitespace-pre-wrap break-words">{application.rejectionReason}</dd>
          </div>}
        </dl>
        {application.legacy ? <p className="text-sm text-muted-foreground">{t('legacy')}</p>
          : <ul className="list-disc space-y-1 pl-5 text-sm">
            {declarations.filter((declaration) => application[declaration]).map((declaration) => <li key={declaration}>{t(declaration)}</li>)}
          </ul>}
        {application.status === 'pending' && <div className="flex flex-wrap gap-2">
          {[true, false].map((approve) => <Button key={String(approve)} size="sm" variant={approve ? 'default' : 'outline'}
            onClick={(event) => {
              focusTarget.current = event.currentTarget;
              setReviewError(undefined);
              setSelection({ application, approve });
            }}>{review(approve ? 'approve' : 'reject')}</Button>)}
        </div>}
      </article>)}
      {!!(cursors.length || page?.nextBeforeId) && <div className="flex flex-wrap gap-2">
        <Button variant="outline" disabled={!page || !cursors.length} onClick={() => {
          resetPage();
          setCursors((current) => current.slice(0, -1));
        }}>{review('previous')}</Button>
        <Button variant="outline" disabled={!page?.nextBeforeId} onClick={() => {
          const next = page?.nextBeforeId;
          if (!next) return;
          resetPage();
          setCursors((current) => [...current, next]);
        }}>{review('next')}</Button>
      </div>}
    </CardContent></Card>
    {selection && <ReviewDecisionDialog path={path + '/' + selection.application.id + '/review'}
      name={selection.application.applicantName ?? selection.application.account} approve={selection.approve}
      onClose={() => setSelection(undefined)} onReviewed={reviewed}
      restoreFocus={() => (focusTarget.current?.isConnected ? focusTarget.current : heading.current)?.focus()} />}
  </>;
}

function ProjectLink({ url }: { url: string }) {
  let safe: URL | undefined;
  try {
    const candidate = new URL(url);
    if (['https:', 'http:'].includes(candidate.protocol) && !candidate.username && !candidate.password) safe = candidate;
  } catch {
    // A legacy application can contain a project URL that predates validation.
  }
  return safe ? <a className="break-all underline" href={safe.href} target="_blank" rel="noreferrer">{url}</a>
    : <span className="break-all">{url}</span>;
}
