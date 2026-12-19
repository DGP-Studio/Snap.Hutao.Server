import type { Metadata } from 'next';
import { PortalShell } from '@/components/portal-chrome';
import { LocaleProvider } from '@/components/locale-provider';
import { ToastProvider } from '@/components/toast-provider';
import './globals.css';

export const metadata: Metadata = {
  title: { default: '胡桃云', template: '%s · 胡桃云' },
  description: '使用胡桃通行证管理云端祈愿记录、兑换码和开发者许可。',
  icons: { icon: '/favicon.ico?v=kirara', apple: '/kirara.png' },
};

const themeScript = "try{var t=localStorage.getItem('hutao-theme');document.documentElement.classList.toggle('dark',t==='dark'||(t!=='light'&&matchMedia('(prefers-color-scheme: dark)').matches))}catch{}";

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="zh-CN" suppressHydrationWarning>
      <head><script dangerouslySetInnerHTML={{ __html: themeScript }} /></head>
      <body>
        <LocaleProvider><ToastProvider><PortalShell>{children}</PortalShell></ToastProvider></LocaleProvider>
      </body>
    </html>
  );
}
