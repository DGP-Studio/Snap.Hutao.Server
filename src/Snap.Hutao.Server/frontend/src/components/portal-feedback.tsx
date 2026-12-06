'use client';

import { Alert, AlertDescription } from '@/components/ui/alert';
import { CircleAlert, CircleCheck, LoaderCircle } from 'lucide-react';
import { useTranslations } from 'next-intl';

export function PortalErrorNotice({ code }: { code?: string }) {
  const t = useTranslations('errors');
  if (!code) return null;
  return (
    <Alert variant="destructive" role="alert">
      <CircleAlert />
      <AlertDescription>{t.has(code) ? t(code) : t('unexpected')}</AlertDescription>
    </Alert>
  );
}

export function SuccessNotice({ children }: { children: React.ReactNode }) {
  return (
    <Alert className="success-notice" role="status">
      <CircleCheck />
      <AlertDescription>{children}</AlertDescription>
    </Alert>
  );
}

export function ActionProgress() {
  return <LoaderCircle aria-hidden="true" className="animate-spin motion-reduce:animate-none" />;
}
