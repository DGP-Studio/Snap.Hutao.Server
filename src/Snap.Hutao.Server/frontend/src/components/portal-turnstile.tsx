'use client';

import { useLocale, useTranslations } from 'next-intl';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { portalJson } from '@/lib/portal';
import { loadTurnstile, type TurnstileAction } from '@/lib/turnstile';
import { PortalErrorNotice } from './portal-feedback';

type Verification = { status: 'loading' | 'pending' | 'disabled' | 'failed' } | { status: 'verified'; token: string };
type TurnstileConfig = { data: { Required?: boolean; Enabled: boolean; SiteKey?: string } };

export function usePortalTurnstile(action: TurnstileAction, active: boolean) {
  const locale = useLocale();
  const [verification, setVerification] = useState<Verification>({ status: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const target = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!active) return;
    let current = true;
    let remove: (() => void) | undefined;
    function fail() {
      if (current) setVerification({ status: 'failed' });
    }

    async function initialize() {
      try {
        const { data } = await portalJson<TurnstileConfig>('/Turnstile/Config');
        if (!current) return;
        if (data.Required === false) {
          setVerification({ status: 'disabled' });
          return;
        }
        if (!data.Enabled || !data.SiteKey) {
          fail();
          return;
        }

        const api = await loadTurnstile();
        if (!current || !target.current) return;
        setVerification({ status: 'pending' });
        const widget = api.render(target.current, {
          sitekey: data.SiteKey,
          action,
          appearance: 'interaction-only',
          theme: 'auto',
          language: locale,
          callback: (token) => { if (current) setVerification({ status: 'verified', token }); },
          'error-callback': fail,
          'timeout-callback': fail,
          'expired-callback': () => {
            if (!current) return;
            setVerification({ status: 'pending' });
            api.reset(widget);
          },
        });
        remove = () => api.remove(widget);
      } catch {
        fail();
      }
    }

    void initialize();
    return () => { current = false; remove?.(); };
  }, [action, active, attempt, locale]);

  function refresh() {
    setVerification({ status: verification.status === 'disabled' ? 'disabled' : 'loading' });
    setAttempt((current) => current + 1);
  }

  return { verification, target, refresh, ready: verification.status === 'disabled' || verification.status === 'verified',
    token: verification.status === 'verified' ? verification.token : undefined };
}

export function PortalTurnstile({ captcha, hideStatus = false }: { captcha: ReturnType<typeof usePortalTurnstile>; hideStatus?: boolean }) {
  const t = useTranslations('login');
  const common = useTranslations('common');
  const { verification, target, refresh } = captcha;
  return <div className="verification" hidden={verification.status === 'disabled'}>
    <div ref={target} aria-label={t('captcha')} />
    {!hideStatus && (verification.status === 'loading' || verification.status === 'pending') && (
      <p className="form-help" role="status">{t(verification.status === 'loading' ? 'captchaLoading' : 'captchaPending')}</p>
    )}
    {verification.status === 'failed' && <div className="stack">
      <PortalErrorNotice code="captchaUnavailable" persistent />
      <Button type="button" variant="outline" className="self-start" onClick={refresh}>{common('retry')}</Button>
    </div>}
  </div>;
}
