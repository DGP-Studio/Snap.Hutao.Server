'use client';

import Image from 'next/image';
import { useEffect, useState } from 'react';
import { portalJson, web } from '@/lib/portal';

export const providers = ['github', 'discord'] as const;
export type Provider = typeof providers[number];
export const providerLabels = { github: 'GitHub', discord: 'Discord' };

export function useProviders() {
  const [available, setAvailable] = useState<Record<Provider, boolean>>({ github: false, discord: false });
  useEffect(() => {
    const abort = new AbortController();
    portalJson<Record<Provider, boolean>>(web + '/auth/providers', 'GET', undefined, abort.signal).then(
      setAvailable,
      () => { if (!abort.signal.aborted) setAvailable({ github: true, discord: false }); },
    );
    return () => abort.abort();
  }, []);
  return available;
}

export function ProviderIcon({ provider }: { provider: Provider }) {
  return provider === 'github'
    ? <Image className="github-mark" src="/github-mark.svg" alt="" width={18} height={18} />
    : <Image className="shrink-0" src="/discord-mark.svg" alt="" width={20} height={15} />;
}
