export const locales = ['zh-CN', 'en'] as const;
export type Locale = (typeof locales)[number];
export const defaultLocale: Locale = 'zh-CN';

export const accountPaths = {
  overview: 'account/',
  redeem: 'account/redeem/',
  gacha: 'account/gacha-export/',
  license: 'account/developer-license/',
  maintenance: 'account/maintenance/user-agent/',
  turnstile: 'account/maintenance/turnstile/',
} as const;

export function localPath(locale: string, page = '') {
  return '/' + locale + '/' + page;
}

export function accountDestination(locale: string, value?: string | null) {
  return Object.values(accountPaths).map((page) => localPath(locale, page))
    .find((path) => path === value) ?? localPath(locale, accountPaths.overview);
}

export function loginPath(locale: string, returnTo: string) {
  return localPath(locale) + '?returnTo=' + encodeURIComponent(accountDestination(locale, returnTo));
}
