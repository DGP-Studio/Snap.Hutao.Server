import type { Metadata } from 'next';
import { RedeemPanel } from '@/components/redeem-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <RedeemPanel />;
}
