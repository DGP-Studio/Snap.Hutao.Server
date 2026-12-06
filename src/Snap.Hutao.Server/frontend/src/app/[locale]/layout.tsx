import type { Metadata } from 'next';
import { hasLocale, NextIntlClientProvider } from 'next-intl';
import { getTranslations, setRequestLocale } from 'next-intl/server';
import { notFound } from 'next/navigation';
import { PortalFooter, PortalHeader } from '@/components/portal-chrome';
import { locales } from '@/i18n/routing';
import '../globals.css';

export function generateStaticParams() {
  return locales.map((locale) => ({ locale }));
}

export async function generateMetadata({ params }: LayoutProps<'/[locale]'>): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: 'common' });
  return {
    title: { default: t('brand'), template: '%s · ' + t('brand') },
    description: t('siteDescription'),
    icons: { icon: '/favicon.ico' },
  };
}

const themeScript = "try{var t=localStorage.getItem('hutao-theme');document.documentElement.classList.toggle('dark',t==='dark'||(t!=='light'&&matchMedia('(prefers-color-scheme: dark)').matches))}catch{}";

export default async function LocaleLayout({ children, params }: LayoutProps<'/[locale]'>) {
  const { locale } = await params;
  if (!hasLocale(locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations('common');

  return (
    <html lang={locale} suppressHydrationWarning>
      <head><script dangerouslySetInnerHTML={{ __html: themeScript }} /></head>
      <body>
        <NextIntlClientProvider>
          <a className="skip-link" href="#main">{t('skip')}</a>
          <PortalHeader />
          {children}
          <PortalFooter />
        </NextIntlClientProvider>
      </body>
    </html>
  );
}
