export type TurnstileAction = 'web_login' | 'web_password_reset' | 'web_register';

type WidgetOptions = {
  sitekey: string;
  action: TurnstileAction;
  appearance: 'interaction-only';
  size: 'flexible' | 'compact';
  'refresh-timeout': 'auto';
  'refresh-expired': 'manual';
  'before-interactive-callback': () => void;
  'after-interactive-callback': () => void;
  theme: 'auto';
  language: string;
  callback: (token: string) => void;
  'error-callback': () => void;
  'expired-callback': () => void;
  'timeout-callback': () => void;
};

type Turnstile = {
  render(container: HTMLElement, options: WidgetOptions): string;
  reset(widget: string): void;
  remove(widget: string): void;
};

declare global {
  interface Window {
    turnstile?: Turnstile;
    hutaoTurnstileReady?: () => void;
  }
}

let sdk: Promise<Turnstile> | undefined;

export function loadTurnstile() {
  if (sdk) return sdk;
  sdk = new Promise<Turnstile>((resolve, reject) => {
    const script = document.createElement('script');
    const timer = window.setTimeout(fail, 15_000);
    function fail() {
      window.clearTimeout(timer);
      script.remove();
      delete window.hutaoTurnstileReady;
      reject(new Error('Turnstile unavailable'));
    }
    window.hutaoTurnstileReady = () => {
      const api = window.turnstile;
      if (typeof api?.render !== 'function' || typeof api?.reset !== 'function' || typeof api?.remove !== 'function') {
        fail();
        return;
      }
      window.clearTimeout(timer);
      script.onerror = null;
      delete window.hutaoTurnstileReady;
      resolve(api);
    };
    script.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit&onload=hutaoTurnstileReady';
    script.async = true;
    script.onerror = fail;
    document.head.appendChild(script);
  }).catch((error) => {
    sdk = undefined;
    throw error;
  });
  return sdk;
}
