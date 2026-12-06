import type { Metadata } from 'next';
import { UserAgentPanel } from '@/components/user-agent-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <UserAgentPanel />;
}
