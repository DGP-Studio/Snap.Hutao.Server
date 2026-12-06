'use client';

import { useFormatter, useTranslations } from 'next-intl';
import { useEffect, useRef, useState } from 'react';
import { CloudDownload, Download } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Checkbox } from '@/components/ui/checkbox';
import { Label } from '@/components/ui/label';
import { Skeleton } from '@/components/ui/skeleton';
import { errorKey, portalJson, portalResponse, web } from '@/lib/portal';
import { PageHeading } from './account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';

type Entry = { Uid: string; ItemCount: number };
const endpoint = web + '/account/gacha-export';
const limit = 100;

export function ExportPanel() {
  const t = useTranslations('export');
  const common = useTranslations('common');
  const format = useFormatter();
  const [rows, setRows] = useState<Entry[]>();
  const [selection, setSelection] = useState<string[]>([]);
  const [readError, setReadError] = useState<string>();
  const [downloadError, setDownloadError] = useState<string>();
  const [attempt, setAttempt] = useState(0);
  const [busy, setBusy] = useState(false);
  const [downloaded, setDownloaded] = useState(false);
  const locked = useRef(false);

  useEffect(() => {
    let current = true;
    portalJson<Entry[]>(endpoint).then(
      (value) => { if (current) setRows(value); },
      (failure) => { if (current) setReadError(errorKey(failure)); },
    );
    return () => { current = false; };
  }, [attempt]);

  function refresh() {
    setRows(undefined);
    setReadError(undefined);
    setDownloadError(undefined);
    setSelection([]);
    setDownloaded(false);
    setAttempt(attempt + 1);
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
      const response = await portalResponse(endpoint, 'POST', { Uids: selection });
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

  return <>
    <PageHeading title={t('title')} description={t('description')} />
    <Card className="form-card export-card"><CardContent className="stack">
      {readError ? <><PortalErrorNotice code={readError} persistent /><Button className="self-start" variant="outline" onClick={refresh}>{common('retry')}</Button></>
        : !rows ? <div role="status" aria-label={common('loading')} className="stack"><Skeleton className="h-12" /><Skeleton className="h-12" /></div>
        : !rows.length ? <div className="empty-state"><CloudDownload /><h2>{t('empty')}</h2><p>{t('emptyDetail')}</p></div>
        : <>
          <div className="list-heading"><h2>{t('select')}</h2><span role="status">{t('selected', { count: selection.length, limit })}</span></div>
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
          <PortalErrorNotice code={downloadError} />
          {downloaded && <SuccessNotice>{t('downloadStarted')}</SuccessNotice>}
          <div className="actions">
            <Button type="button" disabled={busy || !selection.length} onClick={() => void download()}>
              {busy ? <ActionProgress /> : <Download />} {t('download')}
            </Button>
            <Button variant="ghost" type="button" onClick={refresh} disabled={busy}>{t('refresh')}</Button>
          </div>
        </>}
      <a className="external-link" href="https://uigf.org/">{t('about')}</a>
    </CardContent></Card>
  </>;
}
