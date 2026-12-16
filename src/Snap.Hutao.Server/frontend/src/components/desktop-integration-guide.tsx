'use client';

import { BookOpen, X } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog';

const api = '/api/desktop-auth';
const examplePort = '49152';
const exampleUpload = JSON.stringify({
  Uid: '100000003',
  Items: [{
    Id: '9007199254740997',
    GachaType: 400,
    QueryType: 301,
    ItemId: 10000002,
    Time: '2026-12-07T12:00:00+08:00',
  }],
}, null, 2);

export function DesktopIntegrationGuide({ name, clientId, redirectUri, scope }: {
  name: string; clientId: string; redirectUri: string; scope: string;
}) {
  const t = useTranslations('desktopGuide');
  const app = useTranslations('desktopApps');
  const [origin, setOrigin] = useState('');
  const heading = useRef<HTMLHeadingElement>(null);

  return <Dialog onOpenChange={(open) => { if (open) setOrigin(window.location.origin); }}>
    <DialogTrigger asChild>
      <Button type="button" variant="outline" size="sm"><BookOpen />{t('title')}</Button>
    </DialogTrigger>
    <DialogContent className="grid-rows-[auto_minmax(0,1fr)] overflow-hidden sm:max-w-3xl" showCloseButton={false}
      onOpenAutoFocus={(event) => { event.preventDefault(); heading.current?.focus(); }}>
      <div className="flex min-w-0 items-start justify-between gap-3">
        <DialogHeader className="min-w-0 text-left">
          <DialogTitle ref={heading} tabIndex={-1} className="outline-none">{t('title')}</DialogTitle>
          <DialogDescription className="break-words">{t('application', { name })}</DialogDescription>
        </DialogHeader>
        <DialogClose asChild><Button type="button" variant="ghost" size="icon-sm" aria-label={t('close')}><X /></Button></DialogClose>
      </div>
      <div role="region" aria-label={t('title')} tabIndex={0}
        className="min-h-0 min-w-0 space-y-6 overflow-y-auto pr-2 text-sm leading-relaxed focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring">
        <dl className="grid gap-2 rounded-lg border border-border bg-muted/40 px-4 py-3 sm:grid-cols-[auto_minmax(0,1fr)]">
          <dt className="font-medium">{t('service')}</dt><dd className="break-all font-mono text-muted-foreground">{origin}</dd>
          <dt className="font-medium">Client ID</dt><dd className="break-all font-mono text-muted-foreground">{clientId}</dd>
          <dt className="font-medium">{app('redirectUri')}</dt><dd className="break-all font-mono text-muted-foreground">{redirectUri}</dd>
          <dt className="font-medium">{t('approvedScope')}</dt><dd className="break-words font-mono text-muted-foreground">{scope}</dd>
        </dl>
        {origin && <IntegrationSteps origin={origin} clientId={clientId} redirectUri={redirectUri} scope={scope} />}
      </div>
    </DialogContent>
  </Dialog>;
}

function IntegrationSteps({ origin, clientId, redirectUri, scope }: { origin: string; clientId: string; redirectUri: string; scope: string }) {
  const t = useTranslations('desktopGuide');
  const callback = new URL(redirectUri);
  const loopback = callback.protocol === 'http:';
  if (loopback) callback.port = examplePort;
  const runtimeRedirect = loopback ? callback.href : redirectUri;
  const callbackPrefix = (loopback ? 'GET ' : '') + runtimeRedirect;
  const authorization = new URLSearchParams({
    response_type: 'code',
    client_id: clientId,
    redirect_uri: runtimeRedirect,
    scope,
    state: 'STATE',
    code_challenge_method: 'S256',
    code_challenge: 'CODE_CHALLENGE',
  });
  const exchange = new URLSearchParams({
    grant_type: 'authorization_code',
    client_id: clientId,
    redirect_uri: runtimeRedirect,
    code: 'AUTHORIZATION_CODE',
    code_verifier: 'CODE_VERIFIER',
  });
  const refresh = new URLSearchParams({
    grant_type: 'refresh_token',
    client_id: clientId,
    refresh_token: 'REFRESH_TOKEN',
  });
  const tokenRequest = 'POST ' + api + '/token\nContent-Type: application/x-www-form-urlencoded\n\n';

  return <>
    <ol className="list-decimal space-y-6 pl-5 marker:font-semibold">
      <li className="space-y-2 pl-1">
        <h3 className="font-semibold">{t('prepare')}</h3>
        <p>{loopback ? t('prepareListener', { port: examplePort }) : t('prepareHandler')}</p>
        <GuideCode>{runtimeRedirect}</GuideCode>
        <p>{t('preparePkce')}</p>
      </li>
      <li className="space-y-2 pl-1">
        <h3 className="font-semibold">{t('authorize')}</h3>
        <p>{t('authorizeDetail')}</p>
        <GuideCode>{'GET ' + origin + api + '/authorize?' + authorization.toString()}</GuideCode>
      </li>
      <li className="space-y-2 pl-1">
        <h3 className="font-semibold">{t('receive')}</h3>
        <p>{t(loopback ? 'receiveDetail' : 'receiveAppDetail')}</p>
        <GuideCode>{callbackPrefix + '?code=AUTHORIZATION_CODE&state=STATE\n' + callbackPrefix + '?error=access_denied&state=STATE'}</GuideCode>
      </li>
      <li className="space-y-2 pl-1">
        <h3 className="font-semibold">{t('exchange')}</h3>
        <p>{t('exchangeDetail')}</p>
        <GuideCode>{tokenRequest + exchange.toString()}</GuideCode>
        <p>{t('tokenReply')}</p>
      </li>
      <li className="space-y-3 pl-1">
        <h3 className="font-semibold">{t('resources')}</h3>
        <p>{t('resourcesDetail')}</p>
        <GuideCode>{'Authorization: Bearer ACCESS_TOKEN'}</GuideCode>
        <ul className="divide-y divide-border rounded-lg border border-border">
          <li className="space-y-1 px-3 py-2"><code className="break-all">{'GET ' + api + '/me'}</code><p>{t('identityDetail')}</p></li>
          {scope.split(' ').includes('profile') && <li className="space-y-1 px-3 py-2">
            <code className="break-all">{'GET ' + api + '/profile'}</code><p>{t('profileDetail')}</p>
          </li>}
          <li className="space-y-1 px-3 py-2"><code className="break-all">{'GET ' + api + '/gacha/entries'}</code><p>{t('entriesDetail')}</p></li>
          <li className="space-y-1 px-3 py-2">
            <code className="break-all">{'GET ' + api + '/gacha/records/{uid}'}</code><p>{t('recordsDetail')}</p>
          </li>
          <li className="space-y-2 px-3 py-2">
            <code className="break-all">{'POST ' + api + '/gacha/records'}</code><p>{t('uploadDetail')}</p>
            <GuideCode>{'Content-Type: application/json\n\n' + exampleUpload}</GuideCode>
          </li>
          {scope.split(' ').includes('gacha.read') && <li className="space-y-1 px-3 py-2">
            <code>{'POST ' + api + '/gacha/export'}</code><p>{t('exportDetail')}</p><GuideCode>{'{"Uids":["100000003"]}'}</GuideCode>
          </li>}
          {scope.split(' ').includes('gacha.upload') && <li className="space-y-1 px-3 py-2">
            <code>{'GET ' + api + '/gacha/upload-status'}</code><p>{t('uploadStatusDetail')}</p>
          </li>}
          {scope.split(' ').includes('gacha.delete') && <li className="space-y-1 px-3 py-2">
            <code>{'DELETE ' + api + '/gacha/records/{uid}'}</code><p>{t('deleteDetail')}</p>
          </li>}
        </ul>
      </li>
      <li className="space-y-2 pl-1">
        <h3 className="font-semibold">{t('refresh')}</h3>
        <p>{t('refreshDetail')}</p>
        <GuideCode>{tokenRequest + refresh.toString()}</GuideCode>
        <p>{t('refreshRotation')}</p>
      </li>
    </ol>
    <section className="space-y-2 border-t border-border pt-4">
      <h3 className="font-semibold">{t('errors')}</h3>
      <dl className="space-y-2">
        <div><dt className="inline font-mono">400 invalid_client / invalid_scope</dt><dd className="text-muted-foreground">{t('configurationError')}</dd></div>
        <div><dt className="inline font-mono">400 invalid_grant / 401 invalid_token</dt><dd className="text-muted-foreground">{t('tokenError')}</dd></div>
        <div><dt className="inline font-mono">403 insufficient_scope / gacha_upload_unavailable / gacha_delete_unavailable</dt><dd className="text-muted-foreground">{t('permissionError')}</dd></div>
        <div><dt className="inline font-mono">400 invalid_records / 404 / 409 uid_limit</dt><dd className="text-muted-foreground">{t('recordError')}</dd></div>
        <div><dt className="inline font-mono">429 slow_down / 503</dt><dd className="text-muted-foreground">{t('retryError')}</dd></div>
      </dl>
      <p>{t('revokeDetail')}</p>
      <a href="https://github.com/DGP-Studio/Snap.Hutao.Server/blob/main/docs/desktop-authorization.md"
        className="inline-flex rounded-sm font-medium text-primary underline underline-offset-4" target="_blank" rel="noreferrer">
        {t('reference')}
      </a>
    </section>
  </>;
}

function GuideCode({ children }: { children: string }) {
  return <pre className="rounded-md bg-muted/60 p-3 font-mono text-xs leading-relaxed whitespace-pre-wrap break-all"><code>{children}</code></pre>;
}
