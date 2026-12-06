import { getTranslations } from 'next-intl/server';
import { UserAgentPanel } from '@/components/user-agent-panel';

export async function generateMetadata({ params }: PageProps<'/[locale]/account/maintenance/user-agent'>) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'maintenance' });
  return { title: t('title'), robots: { index: false, follow: false } };
}

export default function Page() {
  return <UserAgentPanel />;
}
