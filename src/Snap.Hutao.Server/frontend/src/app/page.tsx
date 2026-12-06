'use client';

import { Suspense } from 'react';
import { useTranslations } from 'next-intl';
import { ArrowUpRight, CloudDownload, KeyRound } from 'lucide-react';
import Link from 'next/link';
import { LoginPanel } from '@/components/login-panel';
import { Skeleton } from '@/components/ui/skeleton';
import { accountPaths, localPath } from '@/i18n/routing';

export default function Landing() {
  const t = useTranslations('landing');

  return (
    <main id="main" className="landing site-width">
      <section className="hero">
        <div className="hero-intro">
          <h1>{t('line1')}{' '}<span>{t('line2')}</span></h1>
          <p className="hero-description">{t('description')}</p>
          <div className="hero-tools">
            <Link href={localPath(accountPaths.gacha)}>
              <CloudDownload aria-hidden="true" />
              <strong>{t('gacha')}</strong>
              <ArrowUpRight aria-hidden="true" className="tool-arrow" />
            </Link>
            <Link href={localPath(accountPaths.redeem)}>
              <KeyRound aria-hidden="true" />
              <strong>{t('redeem')}</strong>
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
        <Link href={localPath(accountPaths.license)}>{t('apply')} <ArrowUpRight size={17} /></Link>
      </section>
    </main>
  );
}
