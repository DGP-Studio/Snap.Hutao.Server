import type { Metadata } from 'next';
import { TurnstileSettingsPanel } from '@/components/turnstile-settings-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <TurnstileSettingsPanel />;
}
