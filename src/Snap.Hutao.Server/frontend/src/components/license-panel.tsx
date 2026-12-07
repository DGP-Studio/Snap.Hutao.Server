'use client';

import { ArrowRight, RefreshCw } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson, web } from '@/lib/portal';
import { PageHeading } from './account-frame';
import { DeveloperApplications } from './desktop-applications';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';
import { useToast } from './toast-provider';

const licensePath = web + '/account/developer-license';

export const projectRoles = ['author', 'coreDeveloper', 'itLead', 'other'] as const;
export const declarations = ['openSourceLicense', 'noGameCheating', 'resourceCopyright'] as const;

type LicenseState = {
  isLicensedDeveloper: boolean;
  githubUsername: string | null;
  application: { status: 'pending' | 'approved' | 'rejected' | 'revoked'; rejectionReason: string | null } | null;
};

export function LicensePanel() {
  const t = useTranslations('license');
  const common = useTranslations('common');
  const [state, setState] = useState<LicenseState>();
  const [error, setError] = useState<string>();
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    void portalJson<LicenseState>(licensePath, 'GET', undefined, controller.signal).then(
      (result) => { if (!controller.signal.aborted) setState(result); },
      (failure: unknown) => { if (!controller.signal.aborted) setError(errorKey(failure)); },
    );
    return () => controller.abort();
  }, [attempt]);

  function refresh() {
    setError(undefined);
    setState(undefined);
    setAttempt((value) => value + 1);
  }

  return <>
    <PageHeading title={t('title')} />
    {error && <div className="stack">
      <PortalErrorNotice code={error} persistent />
      <Button variant="outline" className="self-start" onClick={refresh}>{common('retry')}</Button>
    </div>}
    {!state && !error && <p role="status">{common('loading')}</p>}
    {state?.isLicensedDeveloper && <DeveloperApplications />}
    {state && !state.isLicensedDeveloper && <Card className="form-card">
      <CardHeader><CardTitle><h2>{t('applyTitle')}</h2></CardTitle></CardHeader>
      <CardContent className="stack">
        {state.application?.status === 'pending' ? <>
          <p className="license-state" role="status">{t('pendingDetail')}</p>
          <Button variant="outline" className="self-start" onClick={refresh}><RefreshCw />{t('refresh')}</Button>
        </> : <>
          {state.application?.status === 'rejected' && <div className="space-y-1 rounded-lg border border-border p-4" role="status">
            <p className="font-medium">{t('rejectedDetail')}</p>
            <p className="whitespace-pre-wrap break-words text-sm">{state.application.rejectionReason}</p>
          </div>}
          {state.application?.status === 'revoked' && <p className="license-state" role="status">{t('revokedDetail')}</p>}
          <LicenseForm githubUsername={state.githubUsername} onResult={refresh} />
        </>}
      </CardContent>
    </Card>}
  </>;
}

function LicenseForm({ githubUsername, onResult }: { githubUsername: string | null; onResult: () => void }) {
  const t = useTranslations('license');
  const { showToast } = useToast();
  const locked = useRef(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (locked.current) return;
    const form = new FormData(event.currentTarget);
    locked.current = true;
    setBusy(true);
    setError(undefined);
    try {
      await portalJson(licensePath, 'POST', {
        ApplicantName: String(form.get('applicantName') ?? '').trim(),
        GithubUsername: String(form.get('githubUsername') ?? '').trim(),
        ProjectUrl: String(form.get('projectUrl') ?? '').trim(),
        ProjectRole: form.get('projectRole'),
        OpenSourceLicense: form.has('openSourceLicense'),
        NoGameCheating: form.has('noGameCheating'),
        ResourceCopyright: form.has('resourceCopyright'),
      });
      showToast({ level: 'success', message: t('submitted') });
      onResult();
    } catch (failure) {
      const code = errorKey(failure);
      if (code === 'licensePending' || code === 'alreadyLicensed') onResult();
      else setError(code);
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <form onSubmit={apply} className="stack" aria-busy={busy}>
    <div className="grid gap-4 sm:grid-cols-2">
      <div className="field">
        <Label htmlFor="license-name">{t('applicantName')}</Label>
        <Input id="license-name" name="applicantName" autoComplete="nickname" required maxLength={100} disabled={busy} />
      </div>
      <div className="field">
        <Label htmlFor="license-github">{t('githubUsername')}</Label>
        <Input id="license-github" name="githubUsername" defaultValue={githubUsername ?? undefined}
          autoCapitalize="none" spellCheck={false} pattern="[a-zA-Z0-9\\-]+" maxLength={100} required disabled={busy} />
      </div>
    </div>
    <div className="field">
      <Label htmlFor="license-project">{t('url')}</Label>
      <Input id="license-project" name="projectUrl" type="url" required maxLength={2048} disabled={busy} />
    </div>
    <fieldset className="space-y-2" disabled={busy}>
      <legend className="mb-2 text-sm font-medium">{t('projectRole')}</legend>
      <div className="grid gap-x-4 gap-y-2 sm:grid-cols-2">
        {projectRoles.map((role) => <label key={role} className="flex items-center gap-2 py-1 text-sm">
          <input type="radio" name="projectRole" value={role} required className="size-4 shrink-0 accent-primary" />
          {t(role)}
        </label>)}
      </div>
    </fieldset>
    <fieldset className="space-y-2 border-t border-border pt-3" disabled={busy}>
      <legend className="sr-only">{t('declarationHeading')}</legend>
      {declarations.map((declaration) => <label key={declaration} className="flex items-start gap-2 py-1 text-sm">
        <input type="checkbox" name={declaration} required className="mt-0.5 size-4 shrink-0 accent-primary" />
        {t(declaration)}
      </label>)}
    </fieldset>
    <PortalErrorNotice code={error} persistent />
    <Button type="submit" className="self-start" disabled={busy}>
      {busy ? <ActionProgress /> : <ArrowRight />} {t('submit')}
    </Button>
  </form>;
}
