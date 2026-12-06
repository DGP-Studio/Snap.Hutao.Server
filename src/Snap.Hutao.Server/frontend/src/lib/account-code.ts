'use client';

import { useEffect, useRef, useState } from 'react';
import { errorKey, PortalError, portalJson } from '@/lib/portal';

export type EmailProof = { RequestId: string; Code: string };

export function useAccountCode(endpoint: string) {
  const [requestId, setRequestId] = useState<string>();
  const [remaining, setRemaining] = useState(0);
  const [sending, setSending] = useState(false);
  const [error, setError] = useState<string>();
  const deadline = useRef(0);
  const inFlight = useRef(false);
  const counting = remaining > 0;

  useEffect(() => {
    if (!counting) return;
    const timer = window.setInterval(() => setRemaining(Math.max(0, Math.ceil((deadline.current - Date.now()) / 1000))), 500);
    return () => window.clearInterval(timer);
  }, [counting]);

  function startCountdown(seconds: number) {
    if (!seconds) return;
    deadline.current = Date.now() + seconds * 1000;
    setRemaining(seconds);
  }

  async function send(payload: object) {
    if (inFlight.current || deadline.current > Date.now()) return false;
    inFlight.current = true;
    setSending(true);
    setError(undefined);
    try {
      const data = await portalJson<{ requestId: string; retryAfter: number }>(endpoint, 'POST', payload);
      setRequestId(data.requestId);
      startCountdown(data.retryAfter);
      return true;
    } catch (failure) {
      setError(errorKey(failure));
      if (failure instanceof PortalError && failure.status === 429) startCountdown(failure.retryAfter ?? 0);
      return false;
    } finally {
      inFlight.current = false;
      setSending(false);
    }
  }

  function clear() {
    setRequestId(undefined);
    setError(undefined);
    deadline.current = 0;
    setRemaining(0);
  }

  function proof(form: FormData, field: string): EmailProof | undefined {
    const Code = form.get(field);
    return requestId && typeof Code === 'string' ? { RequestId: requestId, Code } : undefined;
  }

  return { requestId, remaining, sending, error, send, proof, clear };
}
