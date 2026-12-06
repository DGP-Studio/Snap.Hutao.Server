'use client';

import { ChevronLeft, ChevronRight, Sparkles } from 'lucide-react';
import Image from 'next/image';
import { useFormatter, useTranslations } from 'next-intl';
import { Tabs } from 'radix-ui';
import { useMemo, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { wishBannerUrl, wishItemImage } from '@/lib/wish-metadata';
import { sortedCounts, summarizeWishes, type WishEvent, type WishItem, type WishMetadata, type WishRecord } from '@/lib/wish-statistics';

type Summary = ReturnType<typeof summarizeWishes>;
const poolLabels = { 100: 'beginner', 200: 'standard', 301: 'character', 302: 'weapon', 400: 'characterSecond', 500: 'chronicled' } as const;
const detailPageSize = 25;
const dateFormat = { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' } as const;

export function WishViews({ records, metadata, metadataLoading }: {
  records: WishRecord[]; metadata: WishMetadata; metadataLoading: boolean;
}) {
  const t = useTranslations('wish');
  const format = useFormatter();
  const summary = useMemo(() => summarizeWishes(records, metadata), [records, metadata]);
  return <Tabs.Root className="stack" defaultValue="overview">
    <Tabs.List className="wish-tabs" aria-label={t('views')}>
      {(['overview', 'history', 'avatars', 'weapons', 'records'] as const).map((view) =>
        <Tabs.Trigger value={view} key={view}>{t(view)}</Tabs.Trigger>)}
    </Tabs.List>
    <div className="wish-caption" aria-live="polite">
      <strong>{t('pulls', { count: records.length })}</strong>
      {metadataLoading ? <span>{t('loadingMetadata')}</span> : (summary.missingItems > 0 || summary.unmatchedEvents > 0) && <span>{t('incompleteMetadata')}</span>}
    </div>
    <Tabs.Content value="overview" className="wish-overview">
      {summary.pools.map((pool) => <PoolCard key={pool.type} pool={pool} metadata={metadata} />)}
    </Tabs.Content>
    <Tabs.Content value="history">
      <WishHistory events={summary.history} metadata={metadata} />
    </Tabs.Content>
    <Tabs.Content value="avatars">
      <WishInventory items={summary.inventory.filter(({ item }) => item.kind === 'avatar')} />
    </Tabs.Content>
    <Tabs.Content value="weapons">
      <WishInventory items={summary.inventory.filter(({ item }) => item.kind === 'weapon')} />
    </Tabs.Content>
    <Tabs.Content value="records">
      <WishDetails records={records} metadata={metadata} />
    </Tabs.Content>
    <p className="wish-time-note">{t('timesUtc', { date: format.dateTime(new Date(records[0].Time), dateFormat) })}</p>
  </Tabs.Root>;
}

function PoolCard({ pool, metadata }: { pool: Summary['pools'][number]; metadata: WishMetadata }) {
  const t = useTranslations('wish');
  const format = useFormatter();
  function pity(value: typeof pool.fivePity, limit: number) {
    if (!value) return '—';
    const label = t('pityProgress', { count: format.number(value.count), limit });
    return value.known ? label : t('atLeast', { value: label });
  }

  return <Card className="wish-pool">
    <CardContent className="stack">
      <div className="wish-pool-heading"><h2>{t(pool.name)}</h2><span>{t('pulls', { count: pool.total })}</span></div>
      <dl className="wish-metrics">
        <div><dt>{t('pityFive')}</dt><dd>{pity(pool.fivePity, pool.limit)}
          {pool.fivePity && <progress aria-label={t('pityFive')} value={Math.min(pool.fivePity.count, pool.limit)} max={pool.limit} />}
        </dd></div>
        <div><dt>{t('pityFour')}</dt><dd>{pity(pool.fourPity, 10)}
          {pool.fourPity && <progress aria-label={t('pityFour')} value={Math.min(pool.fourPity.count, 10)} max={10} />}
        </dd></div>
        <div><dt>{t('average')}</dt><dd>{pool.average === null ? '—' : format.number(pool.average, { maximumFractionDigits: 1 })}</dd></div>
        {(pool.type === 301 || pool.type === 302) && <div><dt>{t('featuredAverage')}</dt>
          <dd>{pool.featuredAverage === null ? '—' : format.number(pool.featuredAverage, { maximumFractionDigits: 1 })}</dd>
        </div>}
      </dl>
      <div className="wish-rarities" aria-label={t('rarities')}>
        {[[5, pool.five.length], [4, pool.four], [3, pool.three]].map(([rarity, count]) =>
          <span key={rarity} data-rarity={rarity} title={t('stars', { count: rarity })}>{t('starCount', { rarity, count })}</span>)}
      </div>
      {pool.five.length > 0 && <details className="wish-five">
        <summary>{t('fiveHistory')}</summary>
        <ul className="wish-list">
          {pool.five.map(({ record, pulls, featured, guaranteed }) => <li key={record.Id}>
            <WishItemLabel item={metadata.items.get(record.ItemId)} id={record.ItemId} />
            <span>{pulls === null ? '—' : t('pulls', { count: pulls })}</span>
            {guaranteed ? <span className="wish-tag">{t('guaranteed')}</span>
              : featured && <span className="wish-tag">{t('featured')}</span>}
            <time dateTime={record.Time}>{format.dateTime(new Date(record.Time), dateFormat)}</time>
          </li>)}
        </ul>
      </details>}
    </CardContent>
  </Card>;
}

function bannerKey(event: WishEvent) {
  return `${event.type}/${event.from}`;
}

function WishHistory({ events, metadata }: { events: Summary['history']; metadata: WishMetadata }) {
  const t = useTranslations('wish');
  const format = useFormatter();
  const [selectedKey, setSelectedKey] = useState<string>();
  const selected = events.find(({ event }) => bannerKey(event) === selectedKey) ?? events[0];
  if (!selected) return <p className="wish-empty">{t('emptyHistory')}</p>;
  const { event, total, items } = selected;
  // Apply the origin policy to entries already persisted by older portal builds.
  const banner = wishBannerUrl(event.banner);

  return <div className="stack">
    <div className="wish-field">
      <label htmlFor="wish-event">{t('event')}</label>
      <select id="wish-event" className="wish-select" value={bannerKey(event)} onChange={(change) => setSelectedKey(change.target.value)}>
        {events.map(({ event }) => {
          const key = bannerKey(event);
          return <option value={key} key={key}>{event.version} · {event.name}</option>;
        })}
      </select>
    </div>
    <Card><CardContent className="stack">
      {banner && <WishImage key={banner} src={banner} banner />}
      <div className="wish-pool-heading"><h2>{event.name}</h2><span>{t('pulls', { count: total })}</span></div>
      <p className="wish-time-note">{format.dateTimeRange(new Date(event.from), new Date(event.to), dateFormat)}</p>
      <ul className="wish-featured" aria-label={t('featuredItems')}>
        {[...event.featured, ...event.featuredFourStars].map((id) => <li key={id}><WishItemLabel item={metadata.items.get(id)} id={id} /></li>)}
      </ul>
      <WishInventory items={sortedCounts(items)} />
    </CardContent></Card>
  </div>;
}

function WishInventory({ items }: { items: Summary['inventory'] }) {
  const t = useTranslations('wish');
  const format = useFormatter();
  if (!items.length) return <p className="wish-empty">{t('emptyItems')}</p>;
  return <ul className="wish-inventory">
    {items.map(({ item, count }) => <li key={item.id} data-rarity={item.rarity}>
      <WishItemLabel item={item} id={item.id} />
      <span className="wish-item-count">×{format.number(count)}</span>
    </li>)}
  </ul>;
}

function WishDetails({ records, metadata }: { records: WishRecord[]; metadata: WishMetadata }) {
  const t = useTranslations('wish');
  const format = useFormatter();
  const [type, setType] = useState('');
  const [rarity, setRarity] = useState('');
  const [page, setPage] = useState(0);
  const matches = useMemo(() => records.filter((record) => (!type || Number(type) === record.GachaType)
    && (!rarity || Number(rarity) === (metadata.items.get(record.ItemId)?.rarity ?? 0))), [type, rarity, records, metadata]);
  const pageCount = Math.max(1, Math.ceil(matches.length / detailPageSize));
  const current = Math.min(page, pageCount - 1);

  return <div className="stack">
    <div className="wish-filters">
      <div className="wish-field"><label htmlFor="wish-pool-filter">{t('poolFilter')}</label>
        <select id="wish-pool-filter" className="wish-select" value={type} onChange={(event) => { setType(event.target.value); setPage(0); }}>
          <option value="">{t('allPools')}</option>
          {Object.entries(poolLabels).map(([id, label]) => <option key={id} value={id}>{t(label)}</option>)}
        </select>
      </div>
      <div className="wish-field"><label htmlFor="wish-rarity-filter">{t('rarityFilter')}</label>
        <select id="wish-rarity-filter" className="wish-select" value={rarity} onChange={(event) => { setRarity(event.target.value); setPage(0); }}>
          <option value="">{t('allRarities')}</option>
          {[5, 4, 3].map((count) => <option key={count} value={count}>{t('stars', { count })}</option>)}
          <option value="0">{t('unknownRarity')}</option>
        </select>
      </div>
    </div>
    {matches.length ? <ul className="wish-list wish-records">
      {matches.slice(current * detailPageSize, (current + 1) * detailPageSize).map((record) => <li key={record.Id}>
        <WishItemLabel item={metadata.items.get(record.ItemId)} id={record.ItemId} />
        <span>{t(poolLabels[record.GachaType as keyof typeof poolLabels] ?? 'unknownPool')}</span>
        <time dateTime={record.Time}>{format.dateTime(new Date(record.Time), dateFormat)}</time>
      </li>)}
    </ul> : <p className="wish-empty">{t('emptyFilter')}</p>}
    {pageCount > 1 && <div className="wish-pages">
      <Button size="icon" variant="outline" aria-label={t('previous')} disabled={current === 0} onClick={() => setPage(current - 1)}><ChevronLeft /></Button>
      <span role="status">{t('page', { page: current + 1, pages: pageCount })}</span>
      <Button size="icon" variant="outline" aria-label={t('next')} disabled={current === pageCount - 1} onClick={() => setPage(current + 1)}><ChevronRight /></Button>
    </div>}
  </div>;
}

function WishItemLabel({ item, id }: { item?: WishItem; id: number }) {
  const t = useTranslations('wish');
  const src = item && wishItemImage(item);
  return <span className="wish-item" data-rarity={item?.rarity}>
    <span className="wish-item-icon" aria-hidden="true">
      <Sparkles size={16} />
      {src && <WishImage key={src} src={src} />}
    </span>
    <span>
      <strong>{item?.name ?? t('unknownItem', { id: String(id) })}</strong>
      {item && <small>{t('stars', { count: item.rarity })}</small>}
    </span>
  </span>;
}

function WishImage({ src, banner = false }: { src: string; banner?: boolean }) {
  const [failed, setFailed] = useState(false);
  if (failed) return null;
  return <Image src={src} alt="" width={banner ? 960 : 48} height={banner ? 320 : 48}
    className={banner ? 'wish-banner' : 'wish-icon-image'} loading="lazy" referrerPolicy="no-referrer"
    unoptimized onError={() => setFailed(true)} />;
}
