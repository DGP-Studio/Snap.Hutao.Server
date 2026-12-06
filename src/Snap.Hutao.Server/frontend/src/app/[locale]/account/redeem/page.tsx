import { getTranslations } from 'next-intl/server';
import { RedeemPanel } from '@/components/redeem-panel';

export async function generateMetadata({ params }: PageProps<'/[locale]/account/redeem'>) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'redeem' });
  return { title: t('title'), robots: { index: false, follow: false } };
}

export default function Page() {
  return <RedeemPanel />;
}
