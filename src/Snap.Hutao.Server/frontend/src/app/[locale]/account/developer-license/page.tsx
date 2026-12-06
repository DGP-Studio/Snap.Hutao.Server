import { getTranslations } from 'next-intl/server';
import { LicensePanel } from '@/components/license-panel';

export async function generateMetadata({ params }: PageProps<'/[locale]/account/developer-license'>) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'license' });
  return { title: t('title'), robots: { index: false, follow: false } };
}

export default function Page() {
  return <LicensePanel />;
}
