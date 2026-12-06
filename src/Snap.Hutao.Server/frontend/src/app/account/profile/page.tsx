import type { Metadata } from 'next';
import { AccountProfilePanel } from '@/components/account-profile-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <AccountProfilePanel />;
}
