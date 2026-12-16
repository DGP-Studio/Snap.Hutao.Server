'use client';

import { useTranslations } from 'next-intl';
import { useRef, useState, type FormEvent } from 'react';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog';
import { Button } from '@/components/ui/button';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson } from '@/lib/portal';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

export function ReviewDecisionDialog({ path, name, approve, reviewedScope, onClose, onReviewed, restoreFocus }: {
  path: string; name: string; approve: boolean; reviewedScope?: string; onClose: () => void;
  onReviewed: (conflict?: string) => void; restoreFocus: () => void;
}) {
  const t = useTranslations('review');
  const common = useTranslations('common');
  const locked = useRef(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (locked.current) return;
    const form = new FormData(event.currentTarget);
    const reason = String(form.get('reason') ?? '').trim();
    if (!approve && !reason) {
      setError('invalidRequest');
      return;
    }

    locked.current = true;
    setBusy(true);
    setError(undefined);
    try {
      const scope = approve ? reviewedScope : undefined;
      await portalJson(path, 'POST', {
        Approve: approve,
        DisplayedScope: scope,
        ReviewedScope: scope, // Older servers require this field for scope changes and deletion.
        Reason: approve ? undefined : reason,
      });
      onReviewed();
    } catch (failure) {
      const code = errorKey(failure);
      if (code === 'reviewConflict' || code === 'notFound') onReviewed(code);
      else setError(code);
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <Dialog open onOpenChange={(open) => { if (!open && !busy) onClose(); }}>
    <DialogContent onCloseAutoFocus={(event) => { event.preventDefault(); restoreFocus(); }}>
      <DialogHeader>
        <DialogTitle>{t(approve ? 'approveTitle' : 'rejectTitle', { name })}</DialogTitle>
        <DialogDescription>{t(approve ? 'approveDetail' : 'rejectDetail')}</DialogDescription>
      </DialogHeader>
      <form onSubmit={submit} className="stack" aria-busy={busy}>
        {!approve && <div className="field">
          <Label htmlFor="review-reason">{t('reason')}</Label>
          <textarea id="review-reason" name="reason" className="min-h-24 rounded-md border border-input bg-background px-3 py-2 text-sm"
            maxLength={500} required disabled={busy} />
        </div>}
        <PortalErrorNotice code={error} persistent toast={false} />
        <DialogFooter>
          <DialogClose asChild><Button type="button" variant="outline" disabled={busy}>{common('cancel')}</Button></DialogClose>
          <Button type="submit" variant={approve ? 'default' : 'destructive'} disabled={busy}>
            {busy && <ActionProgress />}{t(approve ? 'approve' : 'reject')}
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>;
}
