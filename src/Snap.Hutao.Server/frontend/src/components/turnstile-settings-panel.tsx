'use client';

import { useTranslations } from 'next-intl';
import { Save } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Skeleton } from '@/components/ui/skeleton';
import { Switch } from '@/components/ui/switch';
import { Textarea } from '@/components/ui/textarea';
import { errorKey, portalJson, web } from '@/lib/portal';
import { PageHeading } from './account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';

type Settings = {
  enabled: boolean;
  siteKey: string;
  allowedHostnames: string[];
  hasSecret: boolean;
  revision: string;
};

const endpoint = web + '/maintenance/turnstile';

export function TurnstileSettingsPanel() {
  const t = useTranslations('turnstileSettings');
  const common = useTranslations('common');
  const [settings, setSettings] = useState<Settings>();
  const [enabled, setEnabled] = useState(false);
  const [siteKey, setSiteKey] = useState('');
  const [secretKey, setSecretKey] = useState('');
  const [hosts, setHosts] = useState('');
  const [attempt, setAttempt] = useState(0);
  const [error, setError] = useState<string>();
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const locked = useRef(false);

  function populate(value: Settings) {
    setSettings(value);
    setEnabled(value.enabled);
    setSiteKey(value.siteKey);
    setSecretKey('');
    setHosts(value.allowedHostnames.join('\n'));
  }

  useEffect(() => {
    let current = true;
    portalJson<Settings>(endpoint).then(
      (value) => { if (current) populate(value); },
      (failure) => { if (current) setError(errorKey(failure)); },
    );
    return () => { current = false; };
  }, [attempt]);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!settings || locked.current) return;
    locked.current = true;
    setBusy(true);
    setSaved(false);
    setError(undefined);
    try {
      await portalJson(endpoint, 'PUT', {
        Revision: settings.revision,
        Enabled: enabled,
        SiteKey: siteKey.trim(),
        SecretKey: secretKey.trim() || undefined,
        AllowedHostnames: hosts.split(/\r?\n/).map((host) => host.trim()).filter(Boolean),
      });
      setSecretKey('');
      try {
        populate(await portalJson<Settings>(endpoint));
        setSaved(true);
      } catch (failure) {
        setSettings(undefined);
        setError(errorKey(failure));
      }
    } catch (failure) {
      const code = errorKey(failure);
      if (code === 'turnstileConflict') {
        try {
          populate(await portalJson<Settings>(endpoint));
        } catch {
          setSettings(undefined);
          setSecretKey('');
        }
      }
      setError(code);
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <>
    <PageHeading title={t('title')} description={t('description')} />
    <PortalErrorNotice code={error} />
    {saved && <SuccessNotice>{t('saved')}</SuccessNotice>}
    {!settings ? (
      error ? <Button variant="outline" className="self-start" onClick={() => { setError(undefined); setAttempt(attempt + 1); }}>{common('retry')}</Button>
        : <div role="status" aria-label={common('loading')}><Skeleton className="h-56 w-full max-w-xl" /></div>
    ) : (
      <Card className="form-card"><CardContent>
        <form className="stack" aria-busy={busy} onSubmit={save}>
          <div className="setting-row">
            <div><Label htmlFor="turnstile-enabled">{t('enabled')}</Label><p>{t('enabledHelp')}</p></div>
            <Switch id="turnstile-enabled" checked={enabled} disabled={busy} onCheckedChange={setEnabled} />
          </div>
          <div className="field">
            <Label htmlFor="turnstile-site">{t('siteKey')}</Label>
            <Input id="turnstile-site" autoComplete="off" spellCheck={false} maxLength={256} value={siteKey} onChange={(event) => setSiteKey(event.target.value)} disabled={busy} required={enabled} />
          </div>
          <div className="field">
            <Label htmlFor="turnstile-secret">{t('secretKey')}</Label>
            <Input id="turnstile-secret" type="password" autoComplete="new-password" maxLength={256} value={secretKey} placeholder={settings.hasSecret ? '••••••••••••' : undefined} onChange={(event) => setSecretKey(event.target.value)} disabled={busy} required={enabled && !settings.hasSecret} aria-describedby="turnstile-secret-help" />
            <p className="form-help" id="turnstile-secret-help">{t(settings.hasSecret ? 'secretKeep' : 'secretMissing')}</p>
          </div>
          <div className="field">
            <Label htmlFor="turnstile-hosts">{t('hosts')}</Label>
            <Textarea id="turnstile-hosts" spellCheck={false} value={hosts} onChange={(event) => setHosts(event.target.value)} disabled={busy} required={enabled} aria-describedby="turnstile-hosts-help" />
            <p className="form-help" id="turnstile-hosts-help">{t('hostsHelp')}</p>
          </div>
          <Button className="self-start" type="submit" disabled={busy}>
            {busy ? <ActionProgress /> : <Save />}{t('save')}
          </Button>
        </form>
      </CardContent></Card>
    )}
  </>;
}
