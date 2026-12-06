'use client';

import { useFormatter, useTranslations } from 'next-intl';
import { useRef, useState } from 'react';
import { Download } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Checkbox } from '@/components/ui/checkbox';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog';
import { Label } from '@/components/ui/label';
import { errorKey, portalResponse, web } from '@/lib/portal';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

export type ExportEntry = { Uid: string; ItemCount: number };
export const exportEndpoint = web + '/account/gacha-export';
const limit = 100;

export function ExportPanel({ rows, activeUid }: { rows: ExportEntry[]; activeUid: string }) {
  const t = useTranslations('export');
  const common = useTranslations('common');
  const format = useFormatter();
  const [open, setOpen] = useState(false);
  const [selection, setSelection] = useState<string[]>([]);
  const [downloadError, setDownloadError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [downloaded, setDownloaded] = useState(false);
  const locked = useRef(false);

  function changeOpen(next: boolean) {
    if (locked.current) return;
    setOpen(next);
    if (!next) return;
    setDownloadError(undefined);
    setDownloaded(false);
    setSelection([activeUid]);
  }

  function toggle(uid: string, checked: boolean) {
    setSelection((current) => checked
      ? current.length < limit && !current.includes(uid) ? [...current, uid] : current
      : current.filter((value) => value !== uid));
  }

  async function download() {
    if (locked.current || selection.length === 0) return;
    locked.current = true;
    setBusy(true);
    setDownloadError(undefined);
    setDownloaded(false);
    try {
      const response = await portalResponse(exportEndpoint, 'POST', { Uids: selection });
      const file = await response.blob();
      const name = response.headers.get('content-disposition')?.match(/SnapHutao-UIGF-[\d-]+\.json/i)?.[0] ?? 'SnapHutao-UIGF.json';
      const url = URL.createObjectURL(file);
      const link = document.createElement('a');
      link.href = url;
      link.download = name;
      document.body.appendChild(link);
      link.click();
      link.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 30_000);
      setDownloaded(true);
    } catch (failure) {
      setDownloadError(errorKey(failure));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <Dialog open={open} onOpenChange={changeOpen}>
    <DialogTrigger asChild><Button type="button" variant="outline"><Download />{t('downloadAction')}</Button></DialogTrigger>
    <DialogContent showCloseButton={false}>
      <DialogHeader>
        <DialogTitle>{t('download')}</DialogTitle>
        <DialogDescription>{t('description')}</DialogDescription>
      </DialogHeader>
      <div className="list-heading"><span>{t('select')}</span><span role="status">{t('selected', { count: selection.length, limit })}</span></div>
      <ul className="uid-list">
        {rows.map(({ Uid, ItemCount }) => (
          <li key={Uid}>
            <Label htmlFor={'uid-' + Uid}>
              <Checkbox id={'uid-' + Uid} checked={selection.includes(Uid)} onCheckedChange={(value) => toggle(Uid, value === true)}
                disabled={busy || (selection.length >= limit && !selection.includes(Uid))} />
              <span className="tabular-nums">{Uid}</span>
              <span className="uid-count">{t('records', { count: ItemCount, number: format.number(ItemCount) })}</span>
            </Label>
          </li>
        ))}
      </ul>
      <PortalErrorNotice code={downloadError} persistent toast={false} />
      <p role="status" className={downloaded ? 'text-sm font-medium' : 'sr-only'}>
        {downloaded ? t('downloadStarted') : null}
      </p>
      <DialogFooter>
        <DialogClose asChild><Button type="button" variant="outline" disabled={busy}>{common('cancel')}</Button></DialogClose>
        <Button type="button" disabled={busy || !selection.length} onClick={() => void download()}>
          {busy ? <ActionProgress /> : <Download />} {t('download')}
        </Button>
      </DialogFooter>
    </DialogContent>
  </Dialog>;
}
