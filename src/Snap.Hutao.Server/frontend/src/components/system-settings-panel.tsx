'use client';

import { useEffect, useState } from 'react';
import { useTranslations } from 'next-intl';
import { PageHeading } from './account-frame';
import { PortalErrorNotice, SuccessNotice } from './portal-feedback';
import { TurnstileSettingsPanel } from './turnstile-settings-panel';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Label } from '@/components/ui/label';
import { Switch } from '@/components/ui/switch';
import { errorKey, portalJson, web } from '@/lib/portal';

type Settings = { enabled: boolean; configured: boolean; revision: string };
const endpoint = web + '/maintenance/settings/github';

export function SystemSettingsPanel() {
  const t = useTranslations('sso');
  const common = useTranslations('common');
  const [settings, setSettings] = useState<Settings>();
  const [attempt, setAttempt] = useState(0);
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const [enabled, setEnabled] = useState(false);
  const [error, setError] = useState<string>();

  useEffect(() => {
    const abort = new AbortController();
    portalJson<Settings>(endpoint, 'GET', undefined, abort.signal).then(value => {
      setSettings(value);
      setEnabled(value.enabled);
    }, failure => { if (!abort.signal.aborted) setError(errorKey(failure)); });
    return () => abort.abort();
  }, [attempt]);

  async function save() {
    if (!settings || busy) return;
    setBusy(true);
    setSaved(false);
    setError(undefined);
    try {
      await portalJson(endpoint, 'PUT', { Enabled: enabled, Revision: settings.revision });
      setSaved(true);
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      setSettings(undefined);
      setAttempt(value => value + 1);
      setBusy(false);
    }
  }

  return <>
    <PageHeading title={t('settings')} />
    <TurnstileSettingsPanel />
    <h2 className="text-xl font-semibold">{t('githubSettings')}</h2>
    <Card className="form-card"><CardContent className="stack">
      {settings && <>
        <div className="setting-row">
          <div><Label htmlFor="github-create">{t('allowCreate')}</Label><p>{t('scope')}</p></div>
          <Switch id="github-create" checked={enabled} disabled={busy || (!settings.configured && !enabled)}
            onCheckedChange={value => { setEnabled(value); setSaved(false); }} />
        </div>
        {!settings.configured && <p className="form-help">{t('notConfigured')}</p>}
        <Button className="self-start" disabled={busy || enabled === settings.enabled} onClick={save}>{t('save')}</Button>
      </>}
      <PortalErrorNotice code={error} persistent />
      {!settings && error && <Button variant="outline" onClick={() => { setError(undefined); setAttempt(value => value + 1); }}>{common('retry')}</Button>}
      {saved && <SuccessNotice>{t('saved')}</SuccessNotice>}
    </CardContent></Card>
  </>;
}
