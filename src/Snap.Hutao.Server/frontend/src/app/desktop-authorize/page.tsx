import type { Metadata } from 'next';
import { Suspense } from 'react';
import { DesktopConsentPanel } from '@/components/desktop-consent-panel';
import { PortalHeader } from '@/components/portal-chrome';
import { Skeleton } from '@/components/ui/skeleton';

export const metadata: Metadata = { robots: { index: false, follow: false }, referrer: 'no-referrer' };

export default function Page() {
  return <>
    <PortalHeader />
    <main id="main" className="mx-auto w-full max-w-lg px-4 py-12 sm:py-20">
      <Suspense fallback={<Skeleton className="h-64 w-full" />}>
        <DesktopConsentPanel />
      </Suspense>
    </main>
  </>;
}
