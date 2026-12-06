import { getTranslations } from 'next-intl/server';
import { ExportPanel } from '@/components/export-panel';

export async function generateMetadata({ params }: PageProps<'/[locale]/account/gacha-export'>) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'export' });
  return { title: t('title'), robots: { index: false, follow: false } };
}

export default function Page() {
  return <ExportPanel />;
}
