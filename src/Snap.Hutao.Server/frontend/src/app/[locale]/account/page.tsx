import { getTranslations } from 'next-intl/server';
import { Overview } from '@/components/account-frame';

export async function generateMetadata({ params }: PageProps<'/[locale]/account'>) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'account' });
  return { title: t('overview'), robots: { index: false, follow: false } };
}

export default function Page() {
  return <Overview />;
}
