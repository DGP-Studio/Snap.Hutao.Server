'use client';

import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useLocale, useTranslations } from 'next-intl';
import { ArrowUpRight, Moon, Sun } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { locales, localPath } from '@/i18n/routing';

const resources = [
  ['docs', '/doc/index.html'],
  ['site', 'https://hut.ao/'],
  ['uigf', 'https://uigf.org/'],
  ['support', 'https://afdian.com/a/DismissedLight'],
] as const;

export function PortalHeader() {
  const locale = useLocale();
  const t = useTranslations('common');
  const pathname = usePathname();
  function changeLocale(next: string) {
    if (next === locale || !locales.some((item) => item === next)) return;
    document.cookie = 'NEXT_LOCALE=' + next + '; Path=/; Max-Age=31536000; SameSite=Lax';
    const url = new URL(window.location.href);
    url.pathname = pathname.replace('/' + locale + '/', '/' + next + '/');
    const target = url.searchParams.get('returnTo');
    if (target?.startsWith('/' + locale + '/')) {
      url.searchParams.set('returnTo', target.replace('/' + locale + '/', '/' + next + '/'));
    }
    window.location.assign(url);
  }

  function changeTheme() {
    const dark = document.documentElement.classList.toggle('dark');
    localStorage.setItem('hutao-theme', dark ? 'dark' : 'light');
  }

  return (
    <header className="site-header">
      <div className="site-width header-inner">
        <Link className="brand" href={localPath(locale)}>
          {/* The icon comes from the existing ASP.NET static assets. */}
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img src="/favicon.ico" width={32} height={32} alt="" />
          <span>{t('brand')}</span>
        </Link>
        <div className="header-tools">
          {/* Swagger is served by ASP.NET outside the Next.js router. */}
          {/* eslint-disable-next-line @next/next/no-html-link-for-pages */}
          <a href="/doc/index.html" className="desktop-docs">{t('docs')} <ArrowUpRight size={14} /></a>
          <Select value={locale} onValueChange={changeLocale}>
            <SelectTrigger className="locale-select" aria-label={t('language')}><SelectValue /></SelectTrigger>
            <SelectContent position="popper">
              <SelectItem value="zh-CN">简体中文</SelectItem>
              <SelectItem value="en">English</SelectItem>
            </SelectContent>
          </Select>
          <Button type="button" variant="ghost" size="icon" onClick={changeTheme} aria-label={t('theme')}>
            <Moon className="dark:hidden" />
            <Sun className="hidden dark:block" />
          </Button>
        </div>
      </div>
    </header>
  );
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
