import type { Metadata } from 'next';
import { LicensePanel } from '@/components/license-panel';

export const metadata: Metadata = { title: '开发者平台', robots: { index: false, follow: false } };

export default function Page() {
  return <LicensePanel />;
}
