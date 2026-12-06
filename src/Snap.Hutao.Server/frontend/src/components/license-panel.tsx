'use client';

import { useTranslations } from 'next-intl';
import { ArrowRight } from 'lucide-react';
import { useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson, web } from '@/lib/portal';
import { useToast } from './toast-provider';
import { PageHeading, useAccount } from './account-frame';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

export function LicensePanel() {
  const t = useTranslations('license');
  const { userName, isLicensedDeveloper } = useAccount();
  const { showToast } = useToast();
  const locked = useRef(false);
  const [project, setProject] = useState('');
  const [busy, setBusy] = useState(false);
  const [submitted, setSubmitted] = useState(false);
  const [error, setError] = useState<string>();

  async function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (locked.current || !project.trim()) return;
    locked.current = true;
    setBusy(true);
    setError(undefined);
    try {
      await portalJson(web + '/account/developer-license', 'POST', { ProjectUrl: project.trim() });
      setSubmitted(true);
      showToast({ level: 'success', message: t('submitted') });
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <>
    <PageHeading title={t('title')} description={t('description', { account: userName })} />
    <Card className="form-card"><CardContent>
      {isLicensedDeveloper ? <div className="license-state" role="status">{t('licensed')}</div>
        : submitted ? <div className="license-state">{t('submitted')}</div>
        : <form onSubmit={apply} className="stack" aria-busy={busy}>
          <div className="field">
            <Label htmlFor="project-url">{t('url')}</Label>
            <Input id="project-url" type="url" value={project} onChange={(event) => setProject(event.target.value)} required maxLength={2048} disabled={busy} />
            <p className="form-help">{t('review')}</p>
          </div>
          <PortalErrorNotice code={error} />
          <Button type="submit" className="self-start" disabled={busy || !project.trim()}>
            {busy ? <ActionProgress /> : <ArrowRight />} {t('submit')}
          </Button>
        </form>}
    </CardContent></Card>
  </>;
}
