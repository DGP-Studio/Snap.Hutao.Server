import type { Metadata } from 'next';
import { WishHistoryPanel } from '@/components/wish-history-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <WishHistoryPanel />;
}
