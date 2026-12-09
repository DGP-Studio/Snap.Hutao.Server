import type { Metadata } from 'next';
import { Suspense } from 'react';
import { GithubLinkPanel } from '@/components/github-link-panel';

export const metadata: Metadata = { robots: { index: false, follow: false }, referrer: 'no-referrer' };

export default function Page() {
  return <Suspense><GithubLinkPanel /></Suspense>;
}
