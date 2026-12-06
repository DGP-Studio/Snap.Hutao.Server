import type { Metadata } from 'next';
import { UserManagementPanel } from '@/components/user-management-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <UserManagementPanel />;
}
