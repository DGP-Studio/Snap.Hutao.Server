import type { Metadata } from 'next';
import { Suspense } from 'react';
import { RegistrationPanel } from '@/components/registration-panel';

export const metadata: Metadata = { robots: { index: false, follow: false }, referrer: 'no-referrer' };

export default function Page() {
  return <Suspense><RegistrationPanel /></Suspense>;
}
