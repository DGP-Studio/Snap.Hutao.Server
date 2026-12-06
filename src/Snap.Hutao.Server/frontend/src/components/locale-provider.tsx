'use client';

import { NextIntlClientProvider } from 'next-intl';
import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import englishMessages from '../../messages/en.json';
import chineseMessages from '../../messages/zh-CN.json';
import { defaultLocale, type Locale } from '@/i18n/routing';

const localePreferenceKey = 'hutao-locale';
const LocalePreferenceContext = createContext<((locale: Locale) => void) | null>(null);

function detectLocale(): Locale {
  const language = (navigator.languages.find(Boolean) || navigator.language).toLowerCase();
  return language.startsWith('zh') ? 'zh-CN' : 'en';
}

function readLocalePreference(): Locale | null {
  try {
    const preference = window.localStorage.getItem(localePreferenceKey);
    return preference === 'zh-CN' || preference === 'en' ? preference : null;
  } catch {
    return null;
  }
}

export function LocaleProvider({ children }: { children: ReactNode }) {
  const [locale, setLocale] = useState<Locale>(defaultLocale);
  const chooseLocale = useCallback((nextLocale: Locale) => {
    try {
      window.localStorage.setItem(localePreferenceKey, nextLocale);
    } catch {
      // Keep the choice for this page even when the browser blocks local storage.
    }

    setLocale(nextLocale);
  }, []);

  useEffect(() => {
    function updateLocale() {
      const next = readLocalePreference() ?? detectLocale();
      setLocale(next);
    }

    function handleStorage(event: StorageEvent) {
      if (event.key === localePreferenceKey || event.key === null) {
        updateLocale();
      }
    }

    updateLocale();
    window.addEventListener('languagechange', updateLocale);
    window.addEventListener('storage', handleStorage);
    return () => {
      window.removeEventListener('languagechange', updateLocale);
      window.removeEventListener('storage', handleStorage);
    };
  }, []);

  return (
    <LocalePreferenceContext.Provider value={chooseLocale}>
      <NextIntlClientProvider locale={locale} timeZone="UTC" messages={locale === 'zh-CN' ? chineseMessages : englishMessages}>
        {children}
      </NextIntlClientProvider>
    </LocalePreferenceContext.Provider>
  );
}

export function useLocalePreference() {
  const chooseLocale = useContext(LocalePreferenceContext);
  if (!chooseLocale) {
    throw new Error('useLocalePreference must be used inside LocaleProvider.');
  }

  return chooseLocale;
}
