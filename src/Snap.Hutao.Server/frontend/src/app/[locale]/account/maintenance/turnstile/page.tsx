import { getTranslations } from 'next-intl/server';
import { TurnstileSettingsPanel } from '@/components/turnstile-settings-panel';

export async function generateMetadata({ params }: PageProps<'/[locale]/account/maintenance/turnstile'>) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: 'turnstileSettings' });
  return { title: t('title'), robots: { index: false, follow: false } };
}

export default function Page() {
  return <TurnstileSettingsPanel />;
}
