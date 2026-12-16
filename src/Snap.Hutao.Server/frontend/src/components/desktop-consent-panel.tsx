'use client';

import { ArrowUpRight, Monitor, ShieldCheck } from 'lucide-react';
import { useSearchParams } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { desktopConsentPath, isDesktopConsentRequest, loginPath } from '@/i18n/routing';
import { errorKey, PortalError, portalJson, web } from '@/lib/portal';
import { DesktopPermissions, displayedScope } from './desktop-applications';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

type Consent = {
  name: string;
  publisher: string;
  userId: number;
  userName: string;
  scope: string;
};

export function DesktopConsentPanel() {
  const t = useTranslations('desktopApps');
  const common = useTranslations('common');
  const request = useSearchParams().get('request') ?? '';
  const valid = isDesktopConsentRequest(request);
  const endpoint = web + '/desktop-authorization/' + request;
  const signIn = loginPath(desktopConsentPath + '?request=' + request);
  const [loaded, setLoaded] = useState<{ request: string; consent: Consent }>();
  const consent = loaded?.request === request ? loaded.consent : undefined;
  const [error, setError] = useState<string>();
  const [action, setAction] = useState<'approve' | 'cancel' | 'switch'>();
  const lock = useRef(false);
  const [completed, setCompleted] = useState<{ request: string; callback: string; approved: boolean }>();
  const returnToApp = completed?.request === request ? completed : undefined;
  const returnLink = useRef<HTMLAnchorElement>(null);
  const openedRequest = useRef<string | null>(null);

  useEffect(() => {
    if (!returnToApp || openedRequest.current === request) return;
    openedRequest.current = request;
    returnLink.current?.focus();
    window.location.replace(returnToApp.callback);
  }, [request, returnToApp]);

  useEffect(() => {
    if (!valid) return;
    const controller = new AbortController();
    void portalJson<Consent>(endpoint, 'GET', undefined, controller.signal).then(
      (result) => { if (!controller.signal.aborted) setLoaded({ request, consent: result }); },
      (failure: unknown) => {
        if (controller.signal.aborted) return;
        if (failure instanceof PortalError && failure.status === 401) window.location.replace(signIn);
        else setError(errorKey(failure));
      },
    );
    return () => controller.abort();
  }, [endpoint, request, signIn, valid]);

  async function decide(choice: 'approve' | 'cancel' | 'switch') {
    if (lock.current || !consent) return;
    lock.current = true;
    setAction(choice);
    setError(undefined);
    try {
      if (choice === 'switch') {
        await portalJson(web + '/auth/logout', 'POST');
        window.location.replace(signIn);
        return;
      }

      const approved = choice === 'approve';
      const { callback, openApp } = await portalJson<{ callback: string; openApp?: boolean }>(endpoint, 'POST', {
        UserId: consent.userId,
        Approve: approved,
        DisplayedScope: approved ? displayedScope(consent.scope) : undefined,
      });
      if (openApp) setCompleted({ request, callback, approved });
      else window.location.replace(callback);
    } catch (failure) {
      if (failure instanceof PortalError && failure.status === 401) window.location.replace(signIn);
      else setError(errorKey(failure));
      setAction(undefined);
      lock.current = false;
    }
  }

  const notice = valid ? error : 'desktopRequestExpired';
  const usable = consent && !returnToApp && notice !== 'desktopRequestExpired' && notice !== 'desktopAccountChanged';

  return <Card>
    <CardHeader>
      <div className="mb-2 flex size-11 items-center justify-center rounded-lg bg-primary/10 text-primary">
        <Monitor size={21} aria-hidden="true" />
      </div>
      <CardTitle><h1>{consent ? t('authorizeTitle', { name: consent.name }) : t('authorize')}</h1></CardTitle>
    </CardHeader>
    <CardContent className="stack">
      <PortalErrorNotice code={notice} persistent toast={false} />
      {!consent && !notice && <p role="status">{common('loading')}</p>}
      {notice === 'desktopAccountChanged' && <Button variant="outline" onClick={() => window.location.reload()}>{common('retry')}</Button>}
      {returnToApp && consent && <div className="stack">
        <p role="status">{t(returnToApp.approved ? 'authorizationComplete' : 'authorizationCancelled')}</p>
        <Button asChild className="self-start">
          <a ref={returnLink} href={returnToApp.callback} rel="noreferrer">
            {t('returnToApp', { name: consent.name })}<ArrowUpRight />
          </a>
        </Button>
      </div>}
      {usable && <>
        <dl className="service-list">
          <div><dt>{t('publisher')}</dt><dd className="break-all">{consent.publisher}</dd></div>
          <div><dt>{t('account')}</dt><dd className="break-all">{consent.userName}</dd></div>
        </dl>
        <div className="space-y-2 rounded-lg border border-border bg-muted/30 p-4">
          <h2 className="text-sm font-semibold">{t('permissions')}</h2>
          <DesktopPermissions scope={consent.scope} />
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <Button type="button" onClick={() => void decide('approve')} disabled={!!action}>
            {action === 'approve' ? <ActionProgress /> : <ShieldCheck />}{t('approve')}
          </Button>
          <Button type="button" variant="outline" onClick={() => void decide('cancel')} disabled={!!action}>
            {action === 'cancel' && <ActionProgress />}{common('cancel')}
          </Button>
          <Button type="button" variant="link" onClick={() => void decide('switch')} disabled={!!action}>
            {action === 'switch' && <ActionProgress />}{t('switchAccount')}
          </Button>
        </div>
      </>}
    </CardContent>
  </Card>;
}
