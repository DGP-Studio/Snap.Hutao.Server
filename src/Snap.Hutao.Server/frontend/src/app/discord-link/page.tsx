import type { Metadata } from 'next';
import { Suspense } from 'react';
import { OAuthLinkPanel } from '@/components/oauth-link-panel';

export const metadata: Metadata = { robots: { index: false, follow: false }, referrer: 'no-referrer' };

export default function Page() {
  return <Suspense><OAuthLinkPanel provider="discord" /></Suspense>;
}
