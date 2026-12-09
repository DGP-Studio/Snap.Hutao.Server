import type { Metadata } from 'next';
import { SystemSettingsPanel } from '@/components/system-settings-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <SystemSettingsPanel />;
}
