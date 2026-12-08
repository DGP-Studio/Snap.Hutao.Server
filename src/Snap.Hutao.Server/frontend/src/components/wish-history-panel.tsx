'use client';

import { CloudDownload, RefreshCw } from 'lucide-react';
import { useFormatter, useLocale, useTranslations } from 'next-intl';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { readCapturingRadiance, type CapturingRadianceEstimate } from '@/lib/capturing-radiance';
import { errorKey, portalJson, web } from '@/lib/portal';
import { loadWishMetadata, metadataRefreshInterval } from '@/lib/wish-metadata';
import type { WishMetadata, WishRecord } from '@/lib/wish-statistics';
import { PageHeading, useAccount } from './account-frame';
import { ExportPanel, exportEndpoint, type ExportEntry } from './export-panel';
import { PortalErrorNotice } from './portal-feedback';
import { WishViews } from './wish-views';

type RecordPage = { Items: WishRecord[]; NextBeforeId: string | null; CapturingRadiance?: unknown };
const emptyMetadata: WishMetadata = { items: new Map(), events: [] };

export function WishHistoryPanel() {
  const t = useTranslations('wish');
  const common = useTranslations('common');
  const format = useFormatter();
  const session = useAccount();
  const [attempt, setAttempt] = useState(0);
  const [selection, setSelection] = useState<string>();
  const [result, setResult] = useState<{ attempt: number; rows?: ExportEntry[]; error?: string }>();
  const list = result?.attempt === attempt ? result : undefined;
  const rows = list?.rows;
  const uid = rows?.find((row) => row.Uid === selection)?.Uid ?? rows?.[0]?.Uid;

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    portalJson<ExportEntry[]>(exportEndpoint, 'GET', undefined, signal).then(
      (data) => { if (!signal.aborted) setResult({ attempt, rows: data }); },
      (failure) => { if (!signal.aborted) setResult({ attempt, error: errorKey(failure) }); },
    );
    return () => controller.abort();
  }, [attempt]);

  return <>
    <PageHeading title={t('title')} description={t('description')} />
    {list?.error ? <div className="stack">
      <PortalErrorNotice code={list.error} persistent />
      <Button variant="outline" className="self-start" onClick={() => setAttempt(attempt + 1)}>{common('retry')}</Button>
    </div> : !rows ? <Skeleton className="h-24" role="status" aria-label={common('loading')} />
      : !uid ? <Card><CardContent className="empty-state"><CloudDownload /><h2>{t('empty')}</h2><p>{t('emptyDetail')}</p></CardContent></Card>
        : <>
          <div className="wish-toolbar">
            <div className="wish-field">
              <label id="wish-uid-label" htmlFor="wish-uid">{t('archive')}</label>
              <Select value={uid} onValueChange={setSelection}>
                <SelectTrigger id="wish-uid" aria-labelledby="wish-uid-label" className="wish-select"><SelectValue /></SelectTrigger>
                <SelectContent position="popper" align="start" className="min-w-(--radix-select-trigger-width)">
                  {rows.map((row) => <SelectItem key={row.Uid} value={row.Uid}>
                    {t('archiveOption', { uid: row.Uid, count: format.number(row.ItemCount) })}
                  </SelectItem>)}
                </SelectContent>
              </Select>
            </div>
            <div className="wish-toolbar-actions">
              <ExportPanel rows={rows} activeUid={uid} />
              <Button type="button" variant="outline" size="icon" aria-label={t('refresh')} title={t('refresh')} onClick={() => setAttempt(attempt + 1)}>
                <RefreshCw />
              </Button>
            </div>
          </div>
          <WishArchive key={`${session.userName}/${attempt}/${uid}`} uid={uid} />
        </>}
  </>;
}

function WishArchive({ uid }: { uid: string }) {
  const t = useTranslations('wish');
  const common = useTranslations('common');
  const locale = useLocale();
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{ attempt: number; records?: WishRecord[]; capturingRadiance?: CapturingRadianceEstimate; error?: string }>();
  const archive = result?.attempt === attempt ? result : undefined;
  const records = archive?.records;
  const [catalog, setCatalog] = useState<{ locale: string; records: WishRecord[]; data: WishMetadata }>();
  const metadata = catalog?.locale === locale && catalog.records === records ? catalog.data : undefined;

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    async function readArchive() {
      const all: WishRecord[] = [];
      let capturingRadiance = readCapturingRadiance(undefined);
      let before: string | null = null;
      do {
        const path = web + '/account/gacha-records/' + encodeURIComponent(uid);
        const page: RecordPage = await portalJson(path + (before === null ? '' : '?beforeId=' + encodeURIComponent(before)), 'GET', undefined, signal);
        signal.throwIfAborted();
        // The first page carries the estimate for the UID, not for these rows.
        if (before === null) capturingRadiance = readCapturingRadiance(page.CapturingRadiance);
        all.push(...page.Items);
        before = page.NextBeforeId;
      } while (before !== null);
      return { records: all, capturingRadiance };
    }
    readArchive().then(
      (data) => { if (!signal.aborted) setResult({ attempt, ...data }); },
      (failure) => { if (!signal.aborted) setResult({ attempt, error: errorKey(failure) }); },
    );
    return () => controller.abort();
  }, [uid, attempt]);

  useEffect(() => {
    if (!records?.length) return;
    const controller = new AbortController();
    const { signal } = controller;
    let pending = false;
    const selectedRecords = records;
    const apply = (data: WishMetadata) => {
      if (!signal.aborted) setCatalog({ locale, records: selectedRecords, data });
    };
    async function refresh() {
      if (pending) return;
      pending = true;
      try {
        apply(await loadWishMetadata(locale, selectedRecords, apply, signal));
      } catch {
        apply(emptyMetadata);
      } finally {
        pending = false;
      }
    }
    void refresh();
    const interval = window.setInterval(() => void refresh(), metadataRefreshInterval);
    return () => { controller.abort(); window.clearInterval(interval); };
  }, [locale, records]);

  if (archive?.error) return <div className="stack">
    <PortalErrorNotice code={archive.error} persistent />
    <Button variant="outline" className="self-start" onClick={() => setAttempt(attempt + 1)}>{common('retry')}</Button>
  </div>;
  if (!records) return <Skeleton className="h-48" role="status" aria-label={common('loading')} />;
  if (!records.length) return <p className="text-muted-foreground">{t('empty')}</p>;
  return <WishViews records={records} metadata={metadata ?? emptyMetadata} metadataLoading={!metadata} capturingRadiance={archive?.capturingRadiance} />;
}
