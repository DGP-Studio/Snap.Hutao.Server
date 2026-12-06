import { Suspense } from 'react';
import { ArrowUpRight, CloudDownload, KeyRound } from 'lucide-react';
import Link from 'next/link';
import { getTranslations, setRequestLocale } from 'next-intl/server';
import { LoginPanel } from '@/components/login-panel';
import { Skeleton } from '@/components/ui/skeleton';
import { accountPaths, localPath } from '@/i18n/routing';

export default async function Landing({ params }: PageProps<'/[locale]'>) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations('landing');
  return (
    <main id="main" className="landing site-width">
      <section className="hero">
        <div className="hero-intro">
          <h1>{t('line1')}{' '}<span>{t('line2')}</span></h1>
          <p className="hero-description">{t('description')}</p>
          <div className="hero-tools">
            <Link href={localPath(locale, accountPaths.gacha)}>
              <CloudDownload aria-hidden="true" />
              <span><strong>{t('gacha')}</strong><small>{t('gachaDetail')}</small></span>
              <ArrowUpRight aria-hidden="true" className="tool-arrow" />
            </Link>
            <Link href={localPath(locale, accountPaths.redeem)}>
              <KeyRound aria-hidden="true" />
              <span><strong>{t('redeem')}</strong><small>{t('redeemDetail')}</small></span>
              <ArrowUpRight aria-hidden="true" className="tool-arrow" />
            </Link>
          </div>
        </div>
        <div className="hero-sign-in">
          <Suspense fallback={<Skeleton className="min-h-[430px] w-full" />}>
            <LoginPanel />
          </Suspense>
        </div>
      </section>
      <section className="developer-link">
        <div><h2>{t('license')}</h2><p>{t('licenseDetail')}</p></div>
        <Link href={localPath(locale, accountPaths.license)}>{t('apply')} <ArrowUpRight size={17} /></Link>
      </section>
    </main>
  );
}
