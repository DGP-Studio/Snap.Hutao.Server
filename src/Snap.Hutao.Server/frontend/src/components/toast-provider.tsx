'use client';

import { CircleAlert, CircleCheck, Info, TriangleAlert, X } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';

export type ToastLevel = 'success' | 'error' | 'warning' | 'info';

type ToastNotice = {
  level: ToastLevel;
  message: ReactNode;
  duration?: number;
};

type ToastRecord = Omit<ToastNotice, 'duration'> & {
  id: number;
  expiresAt: number;
};

type ToastContextValue = {
  showToast: (notice: ToastNotice) => void;
};

const ToastContext = createContext<ToastContextValue | undefined>(undefined);
const icons = {
  success: CircleCheck,
  error: CircleAlert,
  warning: TriangleAlert,
  info: Info,
} as const;

export function ToastProvider({ children }: { children: ReactNode }) {
  const t = useTranslations('common');
  const [toasts, setToasts] = useState<ToastRecord[]>([]);
  const nextId = useRef(0);

  const showToast = useCallback(({ level, message, duration }: ToastNotice) => {
    const id = ++nextId.current;
    const lifetime = duration ?? (level === 'error' ? 9000 : 6500);
    setToasts((current) => [{ id, level, message, expiresAt: Date.now() + lifetime }, ...current].slice(0, 4));
  }, []);

  const dismissToast = useCallback((id: number) => {
    setToasts((current) => current.filter((toast) => toast.id !== id));
  }, []);

  useEffect(() => {
    if (!toasts.length) return;
    const nextExpiry = Math.min(...toasts.map((toast) => toast.expiresAt));
    const timer = window.setTimeout(() => {
      const now = Date.now();
      setToasts((current) => current.filter((toast) => toast.expiresAt > now));
    }, Math.max(0, nextExpiry - Date.now()));
    return () => window.clearTimeout(timer);
  }, [toasts]);

  const value = useMemo(() => ({ showToast }), [showToast]);

  return (
    <ToastContext.Provider value={value}>
      {children}
      <div className="toast-viewport" role="region" aria-label={t('notifications')}>
        {toasts.map((toast) => {
          const Icon = icons[toast.level];
          return (
            <div className="toast" data-level={toast.level} key={toast.id}
              role={toast.level === 'error' ? 'alert' : 'status'} aria-atomic="true">
              <Icon className="toast-icon" aria-hidden="true" />
              <div className="toast-message">{toast.message}</div>
              <button type="button" className="toast-dismiss" onClick={() => dismissToast(toast.id)} aria-label={t('dismiss')}>
                <X aria-hidden="true" />
              </button>
            </div>
          );
        })}
      </div>
    </ToastContext.Provider>
  );
}

export function useToast() {
  const context = useContext(ToastContext);
  if (!context) throw new Error('useToast must be used within ToastProvider');
  return context;
}
