import type { Metadata } from 'next';
import { DeveloperLicenseAdmin } from '@/components/developer-license-admin';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <DeveloperLicenseAdmin />;
}
