import { LegacyLocaleRedirect } from '@/components/legacy-locale-redirect';
import { accountPaths, locales } from '@/i18n/routing';

const legacyPaths = ['', ...Object.values(accountPaths).map((path) => path.replace(/\/$/, ''))];

export function generateStaticParams() {
  return locales.flatMap((locale) => legacyPaths.map((path) => ({
    locale,
    legacyPath: path ? path.split('/') : [],
  })));
}

export default function Page() {
  return <LegacyLocaleRedirect />;
}
