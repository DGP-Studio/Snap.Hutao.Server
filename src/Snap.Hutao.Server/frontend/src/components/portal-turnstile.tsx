'use client';

import { CircleAlert, RefreshCw, ShieldCheck } from 'lucide-react';
import { useLocale, useTranslations } from 'next-intl';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { portalJson } from '@/lib/portal';
import { loadTurnstile, type TurnstileAction } from '@/lib/turnstile';
import { ActionProgress } from './portal-feedback';

type Verification = { status: 'loading' | 'pending' | 'interactive' | 'disabled' | 'failed' } | { status: 'verified'; token: string };
type TurnstileConfig = { data: { Required?: boolean; Enabled: boolean; SiteKey?: string } };

export function usePortalTurnstile(action: TurnstileAction, active: boolean) {
  const locale = useLocale();
  const [verification, setVerification] = useState<Verification>({ status: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const target = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!active) return;
    let current = true;
    let observer: ResizeObserver | undefined;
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

        const sitekey = data.SiteKey;
        setVerification({ status: 'loading' });
        const api = await loadTurnstile();
        const element = target.current;
        if (!current || !element) return;

        // Flexible widgets need 300px. Recreate only when crossing this boundary.
        let compact: boolean | undefined;
        function render(width: number) {
          if (!current || !element || width <= 0 || compact === (width < 300)) return;
          compact = width < 300;
          remove?.();
          let live = true;
          const update = (next: Verification) => {
            if (current && live) setVerification(next);
          };
          update({ status: 'pending' });
          const widget = api.render(element, {
            sitekey,
            action,
            appearance: 'interaction-only',
            size: compact ? 'compact' : 'flexible',
            theme: 'auto',
            language: locale,
            'refresh-timeout': 'auto',
            'refresh-expired': 'manual',
            callback: (token) => update({ status: 'verified', token }),
            'error-callback': () => update({ status: 'failed' }),
            'before-interactive-callback': () => update({ status: 'interactive' }),
            'after-interactive-callback': () => {
              if (current && live) setVerification(value => value.status === 'interactive' ? { status: 'pending' } : value);
            },
            'timeout-callback': () => update({ status: 'pending' }),
            'expired-callback': () => {
              if (!current || !live) return;
              update({ status: 'pending' });
              api.reset(widget);
            },
          });
          remove = () => {
            live = false;
            api.remove(widget);
          };
        }

        observer = new ResizeObserver(([entry]) => {
          try {
            render(entry.contentRect.width);
          } catch {
            fail();
          }
        });
        observer.observe(element);
        render(element.clientWidth);
      } catch {
        fail();
      }
    }

    void initialize();
    return () => { current = false; observer?.disconnect(); remove?.(); };
  }, [action, active, attempt, locale]);

  function refresh() {
    setVerification({ status: 'loading' });
    setAttempt((current) => current + 1);
  }

  return { verification, target, refresh, ready: verification.status === 'disabled' || verification.status === 'verified',
    token: verification.status === 'verified' ? verification.token : undefined };
}

export function PortalTurnstile({ captcha }: { captcha: ReturnType<typeof usePortalTurnstile> }) {
  const t = useTranslations('login');
  const common = useTranslations('common');
  const errors = useTranslations('errors');
  const { verification: { status }, target, refresh } = captcha;
  return <div className="verification" hidden={status === 'disabled'}>
    <div className="verification-widget" hidden={status === 'failed'} ref={target} aria-label={t('captcha')} />
    {(status === 'loading' || status === 'pending') && (
      <p className="verification-status" role="status">
        <ActionProgress />{t(status === 'loading' ? 'captchaLoading' : 'captchaPending')}
      </p>
    )}
    {status === 'verified' && <p className="verification-status verification-success" role="status">
      <ShieldCheck aria-hidden="true" />{t('captchaVerified')}
    </p>}
    {status === 'failed' && <div className="verification-error">
      <CircleAlert aria-hidden="true" />
      <span role="alert">{errors('captchaUnavailable')}</span>
      <Button type="button" variant="ghost" size="sm" onClick={refresh}><RefreshCw />{common('retry')}</Button>
    </div>}
  </div>;
}
