import type { Metadata } from 'next';
import { UserActivityPanel } from '@/components/benefit-grant-form';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <UserActivityPanel />;
}
