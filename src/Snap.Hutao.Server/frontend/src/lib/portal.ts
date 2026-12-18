export const web = '/api/web';
export const ua = '/admin/user-agent/api';

export type Session = {
  userId: number;
  userName: string;
  isMaintainer: boolean;
  isLicensedDeveloper: boolean;
  gachaLogExpireAt: string;
  cdnExpireAt: string;
};

export class PortalError extends Error {
  constructor(public readonly status: number, public readonly code?: string, public readonly retryAfter?: number) {
    super(code ?? String(status));
  }
}

export function errorKey(error: unknown) {
  if (!(error instanceof PortalError)) return 'network';
  return error.code ?? ({
    400: 'invalidRequest', 401: 'sessionExpired', 403: 'forbidden',
    404: 'notFound', 409: 'conflict', 429: 'rateLimited', 503: 'unavailable',
  } as Record<number, string>)[error.status] ?? 'unexpected';
}

export async function portalResponse(path: string, method = 'GET', body?: object, signal?: AbortSignal) {
  const headers = new Headers();
  if (method !== 'GET') {
    const csrf = await portalJson<{ token: string }>(web + '/auth/antiforgery');
    headers.set('X-Hutao-CSRF', csrf.token);
  }
  if (body) headers.set('Content-Type', 'application/json');

  const response = await fetch(path, {
    method, headers, body: body ? JSON.stringify(body) : undefined,
    credentials: 'same-origin', cache: 'no-store', signal,
  });

  if (!response.ok) {
    const payload = await response.json().catch(() => null);
    if (!signal?.aborted && response.status === 401 && (path.startsWith(web + '/account/') || path.startsWith(web + '/maintenance/')
      || path.startsWith(ua) || path === web + '/auth/logout' || path === web + '/auth/github/bind' || path === web + '/auth/discord/bind')) {
      window.dispatchEvent(new Event('hutao-session-expired'));
    }
    const retryAfter = Number(response.headers.get('Retry-After'));
    throw new PortalError(response.status, typeof payload?.error === 'string' ? payload.error : undefined, retryAfter > 0 ? retryAfter : undefined);
  }
  return response;
}

export async function portalJson<T>(path: string, method = 'GET', body?: object, signal?: AbortSignal): Promise<T> {
  const response = await portalResponse(path, method, body, signal);
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}
