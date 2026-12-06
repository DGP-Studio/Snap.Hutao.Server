import type { Metadata } from 'next';
import { Overview } from '@/components/account-frame';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <Overview />;
}
