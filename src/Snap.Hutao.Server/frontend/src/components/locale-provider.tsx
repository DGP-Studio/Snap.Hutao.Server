'use client';

import { NextIntlClientProvider } from 'next-intl';
import { useEffect, useState, type ReactNode } from 'react';
import englishMessages from '../../messages/en.json';
import chineseMessages from '../../messages/zh-CN.json';
import { defaultLocale, type Locale } from '@/i18n/routing';

function detectLocale(): Locale {
  const language = (navigator.languages[0] || navigator.language).toLowerCase();
  return language.startsWith('zh') ? 'zh-CN' : 'en';
}

export function LocaleProvider({ children }: { children: ReactNode }) {
  const [locale, setLocale] = useState<Locale>(defaultLocale);

  useEffect(() => {
    function updateLocale() {
      const next = detectLocale();
      setLocale(next);
    }

    updateLocale();
    window.addEventListener('languagechange', updateLocale);
    return () => window.removeEventListener('languagechange', updateLocale);
  }, []);

  return (
    <NextIntlClientProvider locale={locale} timeZone="UTC" messages={locale === 'zh-CN' ? chineseMessages : englishMessages}>
      {children}
    </NextIntlClientProvider>
  );
}
