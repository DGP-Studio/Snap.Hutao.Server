import type { Metadata } from 'next';
import { DesktopApplicationAdminPanel } from '@/components/desktop-applications';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <DesktopApplicationAdminPanel />;
}
