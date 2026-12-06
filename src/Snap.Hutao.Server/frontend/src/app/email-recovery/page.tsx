import type { Metadata } from 'next';
import { EmailRecoveryPanel } from '@/components/email-recovery-panel';

export const metadata: Metadata = { robots: { index: false, follow: false }, referrer: 'no-referrer' };

export default function Page() {
  return <EmailRecoveryPanel />;
}
