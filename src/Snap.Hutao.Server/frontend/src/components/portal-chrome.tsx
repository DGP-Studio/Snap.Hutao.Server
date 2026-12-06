'use client';

import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useLocale, useTranslations } from 'next-intl';
import { ArrowUpRight, Moon, Sun } from 'lucide-react';
import { useEffect } from 'react';
import { Button } from '@/components/ui/button';
import { localPath } from '@/i18n/routing';

const resources = [
  ['docs', '/doc/index.html'],
  ['site', 'https://hut.ao/'],
  ['uigf', 'https://uigf.org/'],
  ['support', 'https://afdian.com/a/DismissedLight'],
] as const;

export function PortalHeader() {
  const t = useTranslations('common');

  function changeTheme() {
    const dark = document.documentElement.classList.toggle('dark');
    localStorage.setItem('hutao-theme', dark ? 'dark' : 'light');
  }

  return (
    <header className="site-header">
      <div className="site-width header-inner">
        <Link className="brand" href={localPath()}>
          {/* The icon comes from the existing ASP.NET static assets. */}
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img src="/favicon.ico" width={32} height={32} alt="" />
          <span>{t('brand')}</span>
        </Link>
        <div className="header-tools">
          {/* Swagger is served by ASP.NET outside the Next.js router. */}
          {/* eslint-disable-next-line @next/next/no-html-link-for-pages */}
          <a href="/doc/index.html" className="desktop-docs">{t('docs')} <ArrowUpRight size={14} /></a>
          <Button type="button" variant="ghost" size="icon" onClick={changeTheme} aria-label={t('theme')}>
            <Moon className="dark:hidden" />
            <Sun className="hidden dark:block" />
          </Button>
        </div>
      </div>
    </header>
  );
}

export function PortalShell({ children }: { children: React.ReactNode }) {
  const common = useTranslations('common');
  const pathname = usePathname();
  const locale = useLocale();
  const account = useTranslations('account');
  const redeem = useTranslations('redeem');
  const exportMessages = useTranslations('export');
  const license = useTranslations('license');
  const maintenance = useTranslations('maintenance');
  const turnstile = useTranslations('turnstileSettings');

  useEffect(() => {
    document.documentElement.lang = locale;
    const path = pathname.replace(/\/+$/, '') || '/';
    const title = path === '/account' ? account('overview')
      : path === '/account/redeem' ? redeem('title')
      : path === '/account/gacha-export' ? exportMessages('title')
      : path === '/account/developer-license' ? license('title')
      : path === '/account/maintenance/user-agent' ? maintenance('title')
      : path === '/account/maintenance/turnstile' ? turnstile('title')
      : common('brand');
    document.title = title === common('brand') ? title : `${title} · ${common('brand')}`;
    document.querySelector('meta[name="description"]')?.setAttribute('content', common('siteDescription'));
  }, [account, common, exportMessages, license, locale, maintenance, pathname, redeem, turnstile]);

  return <>
    <a className="skip-link" href="#main">{common('skip')}</a>
    <PortalHeader />
    {children}
    <PortalFooter />
  </>;
}

export function PortalFooter() {
  const t = useTranslations('common');
  return (
    <footer className="site-footer">
      <div className="site-width footer-inner">
        <span>© DGP Studio</span>
        <nav aria-label={t('resources')}>
          {resources.map(([label, url]) => <a key={label} href={url}>{t(label)}</a>)}
        </nav>
      </div>
    </footer>
  );
}
