'use client';

import { ArrowRight, ChevronRight, CodeXml, KeyRound, LogOut, Settings, Sparkles } from 'lucide-react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { Suspense, useEffect, useState } from 'react';
import { AccountAvatar } from '@/components/account-avatar';
import { LoginPanel } from '@/components/login-panel';
import { PassportSky } from '@/components/passport-sky';
import { ActionProgress, PortalErrorNotice } from '@/components/portal-feedback';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { accountDestination, accountPaths, localPath, loginPath } from '@/i18n/routing';
import { errorKey, PortalError, portalJson, web, type Session } from '@/lib/portal';

export default function Landing() {
  const t = useTranslations('landing');
  const common = useTranslations('common');
  const [session, setSession] = useState<Session | null>();
  const [error, setError] = useState<string>();
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    void portalJson<Session>(web + '/auth/session', 'GET', undefined, controller.signal).then(
      (value) => { if (!controller.signal.aborted) setSession(value); },
      (failure) => {
        if (controller.signal.aborted) return;
        if (failure instanceof PortalError && failure.status === 401) setSession(null);
        else setError(errorKey(failure));
      },
    );
    return () => controller.abort();
  }, [attempt]);

  const loading = <div className="stack min-h-80 justify-center" role="status" aria-label={common('loading')}>
    <Skeleton className="mb-3 h-8 w-2/3" />
    <Skeleton className="h-12" />
    <Skeleton className="h-12" />
    <Skeleton className="mt-3 h-12" />
  </div>;

  let panel = loading;
  if (error) {
    panel = <div className="stack">
      <PortalErrorNotice code={error} persistent toast={false} />
      <Button variant="outline" onClick={() => { setError(undefined); setAttempt(value => value + 1); }}>
        {common('retry')}
      </Button>
    </div>;
  } else if (session !== undefined) {
    panel = session ? <SignedInPanel session={session} /> : <LoginPanel />;
  }

  return (
    <main id="main" className="landing site-width">
      <section className="hero">
        <div className="hero-intro">
          <div className="hero-copy">
            <h1>{t('line1')}{' '}<span>{t('line2')}</span></h1>
            {!session && <p>{t('description')}</p>}
          </div>
          <PassportSky />
        </div>
        <div className="hero-panel">
          <Suspense fallback={loading}>{panel}</Suspense>
        </div>
      </section>
    </main>
  );
}

function SignedInPanel({ session }: { session: Session }) {
  const t = useTranslations();
  const query = useSearchParams();
  const destination = accountDestination(query.get('returnTo'));
  const [signingOut, setSigningOut] = useState(false);
  const [error, setError] = useState<string>();
  const services = [
    { path: accountPaths.gacha, label: t('account.gacha'), Icon: Sparkles },
    { path: accountPaths.redeem, label: t('landing.redeem'), Icon: KeyRound },
    {
      path: accountPaths.license, Icon: CodeXml,
      label: session.isLicensedDeveloper ? t('desktopApps.myApplications') : t('license.applyTitle'),
      detail: session.isLicensedDeveloper ? undefined : t('landing.licenseDetail'),
    },
    ...(session.isMaintainer ? [{ path: accountPaths.settings, label: t('account.settings'), Icon: Settings }] : []),
  ];

  async function signOut() {
    if (signingOut) return;
    setSigningOut(true);
    setError(undefined);
    try {
      await portalJson(web + '/auth/logout', 'POST');
    } catch (failure) {
      if (!(failure instanceof PortalError && failure.status === 401)) {
        setError(errorKey(failure));
        setSigningOut(false);
        return;
      }
    }
    window.location.replace(query.has('returnTo') ? loginPath(destination) : localPath());
  }

  return <>
    <div className="passport-identity">
      <AccountAvatar key={session.userName} email={session.userName} />
      <div>
        <h2>{t('desktopApps.account')}</h2>
        <strong>{session.userName.replace(/^(.{1,2})[^@]*@/u, '$1•••@')}</strong>
      </div>
    </div>
    <div className="passport-actions">
      <Button asChild>
        <Link href={destination} inert={signingOut}>{t('login.openAccount')} <ArrowRight /></Link>
      </Button>
      <Button variant="outline" type="button" onClick={() => void signOut()} disabled={signingOut} aria-busy={signingOut}>
        {signingOut ? <ActionProgress /> : <LogOut />} {t('account.signOut')}
      </Button>
      <PortalErrorNotice code={error} persistent toast={false} />
    </div>
    <nav className="passport-services" aria-label={t('account.services')} inert={signingOut}>
      {services.map(({ path, label, Icon, detail }) => (
        <Link key={path} href={localPath(path)}>
          <Icon size={20} aria-hidden="true" />
          <span>{label}{detail && <small>{detail}</small>}</span>
          <ChevronRight size={16} aria-hidden="true" />
        </Link>
      ))}
    </nav>
  </>;
}
