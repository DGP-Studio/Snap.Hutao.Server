'use client';

import { ChartNoAxesColumnIncreasing, ChevronDown, ChevronLeft, ChevronRight, Grid2X2, List, Sparkles } from 'lucide-react';
import { useFormatter, useTranslations } from 'next-intl';
import { Tabs } from 'radix-ui';
import type { CSSProperties } from 'react';
import { useMemo, useState, useSyncExternalStore } from 'react';
import { CapturingRadianceBadge } from '@/components/capturing-radiance';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { WishImage } from '@/components/wish-image';
import { WishMeasureTabs } from '@/components/wish-measure-tabs';
import { WishSequenceView } from '@/components/wish-sequence-view';
import type { CapturingRadianceEstimate } from '@/lib/capturing-radiance';
import { wishBannerUrl, wishItemImage } from '@/lib/wish-metadata';
import { buildWishSequences, type WishSequence } from '@/lib/wish-sequence';
import { sortedCounts, summarizeWishes, wishItemColor, type WishEvent, type WishItem, type WishMetadata, type WishRecord } from '@/lib/wish-statistics';

type Summary = ReturnType<typeof summarizeWishes>;
const poolLabels = { 100: 'beginner', 200: 'standard', 301: 'character', 302: 'weapon', 400: 'characterSecond', 500: 'chronicled' } as const;
const detailPageSize = 25;
const dateFormat = { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' } as const;
const poolLayoutChangeEvent = 'hutao-pool-layout-change';
const poolLayouts = { grid: 'Grid', list: 'List', sequence: 'Sequence' } as const;
type PoolLayout = keyof typeof poolLayouts;
const archiveLayoutPrefix = 'Control.PanelSelector.StatisticsCard.OrangeList';
const defaultPoolLayout: PoolLayout = 'sequence';
const poolLayoutFallback = new Map<string, PoolLayout>();

function subscribePoolLayout(key: string, onChange: () => void) {
  const onStorage = (event: StorageEvent) => {
    if (event.key === key || event.key === null) onChange();
  };
  window.addEventListener('storage', onStorage);
  window.addEventListener(poolLayoutChangeEvent, onChange);
  return () => {
    window.removeEventListener('storage', onStorage);
    window.removeEventListener(poolLayoutChangeEvent, onChange);
  };
}

function readPoolLayout(key: string): PoolLayout {
  try {
    const stored = window.localStorage.getItem(key);
    if (stored === poolLayouts.list) return 'list';
    if (stored === poolLayouts.grid) return 'grid';
    return defaultPoolLayout;
  } catch {
    return poolLayoutFallback.get(key) ?? defaultPoolLayout;
  }
}

function writePoolLayout(key: string, view: PoolLayout) {
  poolLayoutFallback.set(key, view);
  try {
    window.localStorage.setItem(key, poolLayouts[view]);
  } catch {
    // Keep the current view even when browser storage is unavailable.
  }
  window.dispatchEvent(new Event(poolLayoutChangeEvent));
}

export function WishViews({ records, metadata, metadataLoading, layoutPrefix = archiveLayoutPrefix, confirmedFiveStarCounts, capturingRadiance }: {
  records: WishRecord[]; metadata: WishMetadata; metadataLoading: boolean;
  capturingRadiance?: CapturingRadianceEstimate;
  layoutPrefix?: string;
  confirmedFiveStarCounts?: ReadonlyMap<string, number>;
}) {
  const t = useTranslations('wish');
  const format = useFormatter();
  const summary = useMemo(() => summarizeWishes(records, metadata), [records, metadata]);
  const sequences = useMemo(() => metadataLoading ? undefined : buildWishSequences(records, metadata.items), [records, metadata.items, metadataLoading]);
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
      {summary.pools.map((pool) => <PoolCard key={pool.type} pool={pool} metadata={metadata} sequence={sequences?.get(pool.type)}
        layoutPrefix={layoutPrefix} confirmedFiveStarCounts={confirmedFiveStarCounts}
        capturingRadiance={pool.type === 301 ? capturingRadiance : undefined} />)}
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

function PoolCard({ pool, metadata, sequence, layoutPrefix, confirmedFiveStarCounts, capturingRadiance }: {
  pool: Summary['pools'][number]; metadata: WishMetadata; sequence?: WishSequence; layoutPrefix: string;
  capturingRadiance?: CapturingRadianceEstimate;
  confirmedFiveStarCounts?: ReadonlyMap<string, number>;
}) {
  const t = useTranslations('wish');
  const format = useFormatter();
  const layoutKey = `${layoutPrefix}${({ 301: 0, 302: 1, 500: 2, 200: 3 } as const)[pool.type]}`;
  const view = useSyncExternalStore(
    (onChange) => subscribePoolLayout(layoutKey, onChange),
    () => readPoolLayout(layoutKey),
    () => defaultPoolLayout,
  );
  const [measure, setMeasure] = useState<'statistics' | 'proportion'>('statistics');
  const [expanded, setExpanded] = useState(true);
  const pulls = pool.five.map(({ pulls }) => pulls).filter((count): count is number => count !== null);
  const best = pulls.length ? Math.min(...pulls) : null;
  const worst = pulls.length ? Math.max(...pulls) : null;
  const hasFeaturedAverage = pool.type === 301 || pool.type === 302;
  const dateRange = pool.startTime && pool.endTime
    ? `${new Date(pool.startTime).toISOString().slice(0, 10).replaceAll('-', '.')} - ${new Date(pool.endTime).toISOString().slice(0, 10).replaceAll('-', '.')}`
    : undefined;
  function changeView(next: PoolLayout) {
    writePoolLayout(layoutKey, next);
  }
  function pity(value: typeof pool.fivePity) {
    if (!value) return '—';
    return format.number(value.count);
  }

  return <Card className="wish-pool">
    <CardContent className="wish-pool-content">
      <header className="wish-pool-topbar">
        <h2>{t(pool.name)}</h2>
        <div className="wish-pool-layout" role="group" aria-label={t('itemLayout')}>
          <button type="button" title={t('listLayout')} aria-label={t('listLayout')} aria-pressed={view === 'list'} onClick={() => changeView('list')}><List /></button>
          <button type="button" title={t('gridLayout')} aria-label={t('gridLayout')} aria-pressed={view === 'grid'} onClick={() => changeView('grid')}><Grid2X2 /></button>
          <button type="button" title={t('sequence.layout')} aria-label={t('sequence.layout')} aria-pressed={view === 'sequence'} onClick={() => changeView('sequence')}><ChartNoAxesColumnIncreasing /></button>
          <button type="button" aria-label={expanded ? t('collapsePool') : t('expandPool')} aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
            <ChevronDown className={expanded ? 'wish-chevron-expanded' : ''} />
          </button>
        </div>
      </header>
      <div className="wish-pool-summary">
        <div className="wish-pool-total">
          <div className="wish-pool-count"><strong>{pool.total}</strong><span>{t('pullUnit')}</span></div>
          {capturingRadiance && <CapturingRadianceBadge estimate={capturingRadiance} />}
        </div>
        <div className="wish-pity-bars">
          <div className="wish-pity-bar" data-rarity="5">
            <span>{t('pityFive')}</span><strong>{pity(pool.fivePity)}</strong>
            {pool.fivePity && <i style={{ width: `${Math.min(pool.fivePity.count / pool.limit, 1) * 100}%` }} />}
          </div>
          <div className="wish-pity-bar" data-rarity="4">
            <span>{t('pityFour')}</span><strong>{pity(pool.fourPity)}</strong>
            {pool.fourPity && <i style={{ width: `${Math.min(pool.fourPity.count / 10, 1) * 100}%` }} />}
          </div>
        </div>
      </div>
      {dateRange && <p className="wish-pool-dates">{dateRange}</p>}
      {expanded && <>
        <WishMeasureTabs value={measure} onChange={setMeasure} labels={{ statistics: t('statistics'), proportion: t('proportion'), ariaLabel: t('statisticsViews') }} />
        {measure === 'statistics' ? <div className={`wish-pool-stats ${hasFeaturedAverage ? 'has-featured' : ''}`}>
          <div><span>{t('average')}</span><strong>{pool.average === null ? '—' : t('averageCount', { count: format.number(pool.average, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) })}</strong></div>
          {hasFeaturedAverage && <div><span>{t('featuredAverage')}</span><strong>{pool.featuredAverage === null ? '—' : t('averageCount', { count: format.number(pool.featuredAverage, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) })}</strong></div>}
          <div className="wish-pool-extremes">
            <div><strong>{worst === null ? '—' : t('unluckiest', { count: worst })}</strong></div>
            <div><strong>{best === null ? '—' : t('luckiest', { count: best })}</strong></div>
          </div>
        </div> : <div className="wish-pool-ratios" aria-label={t('rarities')}>
          {[[5, pool.five.length], [4, pool.four], [3, pool.three]].map(([rarity, count]) => {
            const percentage = pool.total ? count / pool.total * 100 : 0;
            return <div key={rarity} data-rarity={rarity}>
              <span>{t('stars', { count: rarity })}</span>
              <strong>{format.number(count)} <small>[{format.number(percentage, { maximumFractionDigits: 2 })}%]</small></strong>
            </div>;
          })}
        </div>}
        {view === 'sequence'
          ? <WishSequenceView sequence={sequence} poolType={pool.type} items={metadata.items} fiveStars={pool.five} confirmedFiveStarCounts={confirmedFiveStarCounts} />
          : <WishPoolItems items={pool.five} metadata={metadata} limit={pool.limit} view={view} />}
      </>}
    </CardContent>
  </Card>;
}

function WishPoolItems({ items, metadata, limit, view }: {
  items: Summary['pools'][number]['five']; metadata: WishMetadata; limit: number; view: 'grid' | 'list';
}) {
  const t = useTranslations('wish');
  const format = useFormatter();
  if (!items.length) return <p className="wish-empty">{t('emptyItems')}</p>;
  return <ul className={`wish-pool-items${view === 'list' ? ' is-list' : ''}`}>
    {items.map(({ record, pulls, featured, guaranteed }) => {
      const item = metadata.items.get(record.ItemId);
      const src = item && wishItemImage(item);
      const name = item?.name ?? t('unknownItem', { id: String(record.ItemId) });
      const color = item ? wishItemColor(item.name) : undefined;
      const time = format.dateTime(new Date(record.Time), dateFormat);
      const style = {
        '--wish-item-color': color,
        '--wish-pull-progress': view === 'list' && pulls !== null ? `${Math.min(pulls / limit, 1) * 100}%` : undefined,
      } as CSSProperties;
      return <li key={record.Id} data-rarity={item?.rarity} data-up={featured === true} data-guaranteed={guaranteed} title={`${name} · ${time}`} style={style}>
        <span className="wish-pool-item-icon">{src && <WishImage src={src} />}</span>
        <span className="wish-pool-item-count">{pulls === null ? '—' : pulls}</span>
        <span className="wish-pool-item-name">{name}</span>
        {view === 'list' && <span className="wish-pool-item-flags">{guaranteed ? t('guaranteed') : featured ? t('featured') : ''}</span>}
      </li>;
    })}
  </ul>;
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
      <label id="wish-event-label" htmlFor="wish-event">{t('event')}</label>
      <Select value={bannerKey(event)} onValueChange={setSelectedKey}>
        <SelectTrigger id="wish-event" aria-labelledby="wish-event-label" className="wish-select"><SelectValue /></SelectTrigger>
        <SelectContent position="popper" align="start" className="min-w-(--radix-select-trigger-width)">
          {events.map(({ event }) => {
            const key = bannerKey(event);
            return <SelectItem value={key} key={key}>{event.version} · {event.name}</SelectItem>;
          })}
        </SelectContent>
      </Select>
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
      <div className="wish-field"><label id="wish-pool-filter-label" htmlFor="wish-pool-filter">{t('poolFilter')}</label>
        <Select value={type || 'all'} onValueChange={(value) => { setType(value === 'all' ? '' : value); setPage(0); }}>
          <SelectTrigger id="wish-pool-filter" aria-labelledby="wish-pool-filter-label" className="wish-select"><SelectValue /></SelectTrigger>
          <SelectContent position="popper" align="start" className="min-w-(--radix-select-trigger-width)">
            <SelectItem value="all">{t('allPools')}</SelectItem>
            {Object.entries(poolLabels).map(([id, label]) => <SelectItem key={id} value={id}>{t(label)}</SelectItem>)}
          </SelectContent>
        </Select>
      </div>
      <div className="wish-field"><label id="wish-rarity-filter-label" htmlFor="wish-rarity-filter">{t('rarityFilter')}</label>
        <Select value={rarity || 'all'} onValueChange={(value) => { setRarity(value === 'all' ? '' : value); setPage(0); }}>
          <SelectTrigger id="wish-rarity-filter" aria-labelledby="wish-rarity-filter-label" className="wish-select"><SelectValue /></SelectTrigger>
          <SelectContent position="popper" align="start" className="min-w-(--radix-select-trigger-width)">
            <SelectItem value="all">{t('allRarities')}</SelectItem>
            {[5, 4, 3].map((count) => <SelectItem key={count} value={String(count)}>{t('stars', { count })}</SelectItem>)}
            <SelectItem value="0">{t('unknownRarity')}</SelectItem>
          </SelectContent>
        </Select>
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
