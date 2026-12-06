'use client';

import Link from 'next/link';
import Image from 'next/image';
import { usePathname } from 'next/navigation';
import { useFormatter, useTranslations } from 'next-intl';
import { Activity, ArrowUpRight, CloudDownload, FileCheck2, KeyRound, LayoutDashboard, LogOut, ShieldCheck, ShieldHalf, UserRound, UsersRound } from 'lucide-react';
import { createContext, useContext, useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { accountPaths, localPath, loginPath } from '@/i18n/routing';
import { errorKey, PortalError, portalJson, web, type Session } from '@/lib/portal';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

const SessionContext = createContext<Session | null>(null);

const accountLinks = [
  ['overview', LayoutDashboard], ['redeem', KeyRound], ['gacha', CloudDownload],
  ['license', FileCheck2], ['profile', UserRound],
] as const;

const maintainerLinks = [
  ['maintenance', ShieldCheck], ['turnstile', ShieldHalf], ['users', UsersRound], ['userActivity', Activity],
] as const;

export function useAccount() {
  const session = useContext(SessionContext);
  if (!session) throw new Error('Account context is missing');
  return session;
}

export function AccountFrame({ children }: { children: React.ReactNode }) {
  const pathname = usePathname();
  const t = useTranslations('account');
  const common = useTranslations('common');
  const [session, setSession] = useState<Session>();
  const [error, setError] = useState<string>();
  const [attempt, setAttempt] = useState(0);
  const [signingOut, setSigningOut] = useState(false);

  useEffect(() => {
    let current = true;
    const redirect = () => window.location.replace(loginPath(window.location.pathname));
    window.addEventListener('hutao-session-expired', redirect);
    portalJson<Session>(web + '/auth/session').then(
      (value) => { if (current) setSession(value); },
      (failure) => {
        if (!current) return;
        if (failure instanceof PortalError && failure.status === 401) redirect();
        else setError(errorKey(failure));
      },
    );
    return () => { current = false; window.removeEventListener('hutao-session-expired', redirect); };
  }, [attempt, pathname]);

  async function signOut() {
    if (signingOut) return;
    setSigningOut(true);
    setError(undefined);
    try {
      await portalJson(web + '/auth/logout', 'POST');
      window.location.replace(localPath());
    } catch (failure) {
      setError(errorKey(failure));
      setSigningOut(false);
    }
  }

  if (!session) {
    return <main id="main" className="site-width account-loading">
      {error ? <div className="stack"><PortalErrorNotice code={error} persistent /><Button variant="outline" onClick={() => { setError(undefined); setAttempt(attempt + 1); }}>{common('retry')}</Button></div>
        : <div className="stack" role="status" aria-label={common('loading')}><Skeleton className="h-12 w-56" /><Skeleton className="h-52 w-full" /></div>}
    </main>;
  }

  const restricted = !session.isMaintainer && maintainerLinks.some(([page]) => pathname === localPath(accountPaths[page]));
  function navigationLinks(entries: typeof accountLinks | typeof maintainerLinks) {
    return entries.map(([key, Icon]) => {
      const href = localPath(accountPaths[key]);
      return <Link key={key} href={href} aria-current={pathname === href ? 'page' : undefined}>
        <Icon size={18} aria-hidden="true" />{t(key)}
      </Link>;
    });
  }

  return (
    <SessionContext.Provider value={session}>
      <div className="site-width account-shell">
        <aside className="account-nav" aria-label={t('navigation')}>
          <div className="account-nav-links">
            <div className="account-nav-heading"><strong>{t('workspace')}</strong></div>
            <nav aria-label={t('navigation')}>{navigationLinks(accountLinks)}</nav>
            {session.isMaintainer && <div className="account-admin">
              <h2 id="maintainer-tools">{t('adminTools')}</h2>
              <nav aria-labelledby="maintainer-tools">{navigationLinks(maintainerLinks)}</nav>
            </div>}
          </div>
          <div className="account-nav-user">
            <AccountAvatar key={session.userName} email={session.userName} />
            <div className="account-user-details">
              <strong>{session.userName}</strong>
              <span>{session.isMaintainer ? t('adminTools') : t('workspace')}</span>
            </div>
            <Button className="sign-out" type="button" variant="ghost" size="icon" onClick={() => void signOut()} disabled={signingOut} aria-label={t('signOut')} title={t('signOut')}>
              {signingOut ? <ActionProgress /> : <LogOut />}
            </Button>
          </div>
        </aside>
        <main id="main" className="account-content">
          <PortalErrorNotice code={error} persistent />
          {restricted ? (
            <div className="stack"><PortalErrorNotice code="forbidden" persistent /></div>
          ) : children}
        </main>
      </div>
    </SessionContext.Provider>
  );
}

function AccountAvatar({ email }: { email: string }) {
  const [gravatar, setGravatar] = useState<string>();
  const [failed, setFailed] = useState(false);
  const normalizedEmail = email.trim().toLowerCase();
  const qqId = /^([1-9]\d{4,10})@qq\.com$/.exec(normalizedEmail)?.[1];
  const src = qqId ? `https://q1.qlogo.cn/g?b=qq&nk=${qqId}&s=640` : gravatar;

  useEffect(() => {
    if (qqId) return;
    let current = true;
    void Promise.resolve()
      .then(() => crypto.subtle.digest('SHA-256', new TextEncoder().encode(normalizedEmail)))
      .then((digest) => {
        if (!current) return;
        const hash = Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, '0')).join('');
        setGravatar(`https://www.gravatar.com/avatar/${hash}?d=identicon&s=128`);
      }).catch(() => { if (current) setFailed(true); });

    return () => { current = false; };
  }, [normalizedEmail, qqId]);

  return <div className="account-avatar" aria-hidden="true">
    {src && !failed ? <Image src={src} alt="" width={128} height={128} unoptimized onError={() => setFailed(true)} /> : <UserRound size={18} />}
  </div>;
}

export function PageHeading({ title, description }: { title: string; description?: string }) {
  return <header className="page-heading"><h1>{title}</h1>{description && <p>{description}</p>}</header>;
}

export function Overview() {
  const t = useTranslations('account');
  const format = useFormatter();
  const session = useAccount();
  const services = [
    [t('gachaCloud'), session.gachaLogExpireAt],
    [t('downloads'), session.cdnExpireAt],
  ] as const;
  return <>
    <PageHeading title={t('overview')} description={t('overviewDetail')} />
    <Card className="overview-card">
      <CardHeader><CardTitle><h2>{t('services')}</h2></CardTitle></CardHeader>
      <CardContent>
        <dl className="service-list">
          {services.map(([name, expiry]) => {
            const date = new Date(expiry);
            return <div key={name}><dt>{name}</dt><dd>{date.getTime() > 0 ? t('expires', { date: format.dateTime(date, { dateStyle: 'medium', timeZone: 'UTC' }) }) : t('inactive')}</dd></div>;
          })}
          <div><dt>{t('license')}</dt><dd>{session.isLicensedDeveloper ? t('licensed') : t('unlicensed')}</dd></div>
        </dl>
      </CardContent>
    </Card>
    <div className="overview-links">
      {accountLinks.slice(1).map(([key, Icon]) => (
        <Link key={key} href={localPath(accountPaths[key])}><Icon size={19} /> <span>{t(key)}</span><ArrowUpRight size={16} /></Link>
      ))}
    </div>
  </>;
}
