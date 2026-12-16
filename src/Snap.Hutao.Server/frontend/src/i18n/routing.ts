export const locales = ['zh-CN', 'en'] as const;
export type Locale = (typeof locales)[number];
export const defaultLocale: Locale = 'zh-CN';

export const accountPaths = {
  overview: 'account/',
  profile: 'account/profile/',
  redeem: 'account/redeem/',
  gacha: 'account/gacha-export/',
  license: 'account/developer-license/',
  maintenance: 'account/maintenance/user-agent/',
  settings: 'account/maintenance/settings/',
  turnstile: 'account/maintenance/turnstile/',
  users: 'account/maintenance/users/',
  userActivity: 'account/maintenance/user-activity/',
  desktopApps: 'account/maintenance/desktop-applications/',
  developerLicenses: 'account/maintenance/developer-licenses/',
} as const;

export const desktopConsentPath = '/desktop-authorize/';

export function isDesktopConsentRequest(value: string) {
  return /^(?:v[23]_)?[A-Za-z0-9_-]{43}$/.test(value);
}

export function localPath(page = '') {
  return page ? '/' + page.replace(/^\/+/, '') : '/';
}

export function accountDestination(value?: string | null) {
  const destination = value?.replace(/^\/(?:zh-CN|en)(?=\/|$)/i, '') ?? null;
  const consent = desktopConsentPath + '?request=';
  if (destination?.startsWith(consent) && isDesktopConsentRequest(destination.slice(consent.length))) return destination;
  return Object.values(accountPaths).map((page) => localPath(page))
    .find((path) => path === destination) ?? localPath(accountPaths.overview);
}

export function loginPath(returnTo: string) {
  return localPath() + '?returnTo=' + encodeURIComponent(accountDestination(returnTo));
}
