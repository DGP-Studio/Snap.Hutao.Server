import type { Metadata } from 'next';
import { ExportPanel } from '@/components/export-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <ExportPanel />;
}
