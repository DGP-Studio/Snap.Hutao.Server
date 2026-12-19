'use client';

import Image from 'next/image';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useLocale, useTranslations } from 'next-intl';
import { ArrowUpRight, Languages, Moon, Sun } from 'lucide-react';
import { useEffect } from 'react';
import { useLocalePreference } from '@/components/locale-provider';
import { Button } from '@/components/ui/button';
import { localPath, type Locale } from '@/i18n/routing';

const resources = [
  ['docs', '/doc/index.html'],
  ['site', 'https://hut.ao/'],
  ['uigf', 'https://uigf.org/'],
  ['support', 'https://afdian.com/a/DismissedLight'],
] as const;

export function PortalHeader({ navigation }: { navigation?: React.ReactNode }) {
  const t = useTranslations('common');
  const locale = useLocale();
  const chooseLocale = useLocalePreference();
  const nextLocale: Locale = locale === 'zh-CN' ? 'en' : 'zh-CN';
  const currentLocaleName = t(locale === 'zh-CN' ? 'chineseSimplified' : 'english');
  const nextLocaleName = t(nextLocale === 'zh-CN' ? 'chineseSimplified' : 'english');

  function changeTheme(event: React.MouseEvent<HTMLButtonElement>) {
    const root = document.documentElement;
    const triggerRect = event.currentTarget.getBoundingClientRect();
    const x = event.clientX || triggerRect.left + triggerRect.width / 2;
    const y = event.clientY || triggerRect.top + triggerRect.height / 2;
    const endRadius = Math.hypot(
      Math.max(x, window.innerWidth - x),
      Math.max(y, window.innerHeight - y),
    );

    function applyNextTheme() {
      const dark = root.classList.toggle('dark');
      try {
        localStorage.setItem('hutao-theme', dark ? 'dark' : 'light');
      } catch {
        // The theme still changes for this page when storage is unavailable.
      }
    }

    function cleanUpTransition() {
      root.classList.remove('theme-view-transition');
      root.style.removeProperty('--theme-transition-x');
      root.style.removeProperty('--theme-transition-y');
    }

    const prefersReducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (!document.startViewTransition || prefersReducedMotion) {
      applyNextTheme();
      return;
    }

    if (root.classList.contains('theme-view-transition')) {
      return;
    }

    root.style.setProperty('--theme-transition-x', `${x}px`);
    root.style.setProperty('--theme-transition-y', `${y}px`);
    root.classList.add('theme-view-transition');

    let transition: ViewTransition;
    try {
      transition = document.startViewTransition(applyNextTheme);
    } catch {
      cleanUpTransition();
      applyNextTheme();
      return;
    }

    void transition.ready.then(() => {
      root.animate(
        {
          clipPath: [
            `circle(0px at ${x}px ${y}px)`,
            `circle(${endRadius}px at ${x}px ${y}px)`,
          ],
        },
        {
          duration: 500,
          easing: 'ease-out',
          fill: 'both',
          pseudoElement: '::view-transition-new(root)',
        },
      );
    }).catch(() => undefined);

    void transition.finished.then(cleanUpTransition, cleanUpTransition);
  }

  return (
    <header className="site-header">
      <div className="site-width header-inner">
        <Link className="brand" href={localPath()}>
          <Image src="/bettergi-cloud.png" width={56} height={56} alt="" unoptimized loading="eager" />
          <span>{t('brand')}</span>
        </Link>
        <div className="header-tools">
          {navigation}
          {/* Swagger is served by ASP.NET outside the Next.js router. */}
          {/* eslint-disable-next-line @next/next/no-html-link-for-pages */}
          <a href="/doc/index.html" className="desktop-docs">{t('docs')} <ArrowUpRight size={14} /></a>
          <Button
            type="button"
            variant="outline"
            size="sm"
            className="language-toggle"
            onClick={() => chooseLocale(nextLocale)}
            aria-label={t('switchLanguageTo', { language: nextLocaleName })}
          >
            <Languages />
            <span>{currentLocaleName}</span>
          </Button>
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
  const wish = useTranslations('wish');
  const license = useTranslations('license');
  const desktopApps = useTranslations('desktopApps');
  const maintenance = useTranslations('maintenance');
  const turnstile = useTranslations('turnstileSettings');

  useEffect(() => {
    document.documentElement.lang = locale;
    const path = pathname.replace(/\/+$/, '') || '/';
    const title = path === '/account' ? account('overview')
      : path === '/account/redeem' ? redeem('title')
      : path === '/account/gacha-export' ? wish('title')
      : path === '/account/developer-license' ? license('title')
      : path === '/account/maintenance/developer-licenses' ? license('adminTitle')
      : path === '/account/maintenance/desktop-applications' ? desktopApps('adminTitle')
      : path === '/account/maintenance/user-agent' ? maintenance('title')
      : path === '/account/maintenance/settings' ? account('settings')
      : path === '/account/maintenance/turnstile' ? turnstile('title')
      : '';

    function applyTitle() {
      const brand = common(document.visibilityState === 'visible' ? 'brand' : 'backgroundBrand');
      const localizedTitle = title ? `${title} · ${brand}` : brand;
      if (document.title !== localizedTitle) document.title = localizedTitle;
    }

    applyTitle();
    document.addEventListener('visibilitychange', applyTitle);
    // Next can replace the static title when its navigation payload finishes loading.
    const observer = new MutationObserver(applyTitle);
    observer.observe(document.head, { childList: true, characterData: true, subtree: true });
    document.querySelector('meta[name="description"]')?.setAttribute('content', common('siteDescription'));
    return () => {
      document.removeEventListener('visibilitychange', applyTitle);
      observer.disconnect();
    };
  }, [account, common, desktopApps, wish, license, locale, maintenance, pathname, redeem, turnstile]);

  const isAccount = pathname === '/account' || pathname.startsWith('/account/');
  return <>
    <a className="skip-link" href="#main">{common('skip')}</a>
    {!isAccount && <PortalHeader />}
    {children}
    {!isAccount && <PortalFooter />}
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
