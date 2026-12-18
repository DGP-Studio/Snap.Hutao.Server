'use client';

import { LoaderCircle } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { useEffect, useRef, type ReactNode } from 'react';
import { useToast, type ToastLevel } from './toast-provider';

const warningCodes = new Set([
  'captchaUnavailable', 'conflict', 'csrf', 'licensePending', 'policyConflict', 'rateLimited', 'reviewConflict', 'sessionExpired', 'turnstileConflict',
]);

export function PortalErrorNotice({ code, persistent = false, toast = true }: { code?: string; persistent?: boolean; toast?: boolean }) {
  const t = useTranslations('errors');
  const { showToast } = useToast();
  const lastMessage = useRef<string | undefined>(undefined);
  const message = code ? t.has(code) ? t(code) : t('unexpected') : undefined;
  const level: ToastLevel = code === 'oauthCancelled' || code === 'discordOauthCancelled' ? 'info' : code && warningCodes.has(code) ? 'warning' : 'error';
  const key = toast && code && message ? `${level}:${code}:${message}` : undefined;

  useEffect(() => {
    if (!message || !key) {
      lastMessage.current = undefined;
      return;
    }
    if (lastMessage.current === key) return;
    lastMessage.current = key;
    showToast({ level, message });
  }, [key, level, message, showToast]);

  return persistent && message ? <div className="persistent-error" role="alert">{message}</div> : null;
}

export function SuccessNotice({ children }: { children: ReactNode }) {
  const { showToast } = useToast();
  const lastMessage = useRef<ReactNode>(undefined);

  useEffect(() => {
    if (lastMessage.current === children) return;
    lastMessage.current = children;
    showToast({ level: 'success', message: children });
  }, [children, showToast]);

  return null;
}

export function ActionProgress() {
  return <LoaderCircle aria-hidden="true" className="animate-spin motion-reduce:animate-none" />;
}
