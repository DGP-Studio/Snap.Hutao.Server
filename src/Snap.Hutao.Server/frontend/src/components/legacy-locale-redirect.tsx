'use client';

import { useEffect } from 'react';

function removeLocalePrefix(path: string) {
  return path.replace(/^\/(?:zh-CN|en)(?=\/|$)/i, '') || '/';
}

export function LegacyLocaleRedirect() {
  useEffect(() => {
    const url = new URL(window.location.href);
    url.pathname = removeLocalePrefix(url.pathname);
    const returnTo = url.searchParams.get('returnTo');
    if (returnTo?.startsWith('/')) url.searchParams.set('returnTo', removeLocalePrefix(returnTo));
    window.location.replace(url.toString());
  }, []);

  return <main className="site-width legacy-redirect" role="status"><span aria-hidden="true">…</span></main>;
}
