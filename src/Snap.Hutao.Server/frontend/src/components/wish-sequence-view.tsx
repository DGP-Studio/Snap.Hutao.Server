'use client';

import { ChevronLeft, ChevronRight, Sparkles } from 'lucide-react';
import { useFormatter, useTranslations } from 'next-intl';
import { memo, useEffect, useId, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent, type PointerEvent, type Ref } from 'react';
import { createPortal } from 'react-dom';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { WishImage } from '@/components/wish-image';
import { wishItemImage } from '@/lib/wish-metadata';
import { spectrumGeometry, spectrumHeight, spectrumLuckColor, spectrumMinWidth, spectrumPadding, type SequencePull, type SequenceRarity, type WishFragment, type WishSequence } from '@/lib/wish-sequence';
import type { WishItem, WishMetadata, WishRecord } from '@/lib/wish-statistics';

const fragmentsPerPage = 12;
const centerY = spectrumHeight / 2;
const rankFourHeight = 9;
const emptyCurrent: WishFragment = { id: 'current', pulls: [], startsAtArchiveEdge: false, fourStars: 0, unknown: 0 };
const dateFormat = { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' } as const;
type FiveStarLabel = { record: WishRecord; featured?: boolean; guaranteed: boolean };
type SpectrumGeometry = ReturnType<typeof spectrumGeometry>;

export function WishSequenceView({ sequence, poolType, items, fiveStars, confirmedFiveStarCounts }: {
  sequence?: WishSequence; poolType: number; items: WishMetadata['items']; fiveStars: readonly FiveStarLabel[];
  confirmedFiveStarCounts?: ReadonlyMap<string, number>;
}) {
  const t = useTranslations('wish');
  const format = useFormatter();
  const [page, setPage] = useState(0);
  const [viewportWidth, setViewportWidth] = useState(0);
  const viewport = useRef<HTMLDivElement>(null);
  const labels = useMemo(() => new Map(fiveStars.map((item) => [item.record.Id, item])), [fiveStars]);
  const scale = sequence?.scale ?? 0;
  const geometry = useMemo(() => spectrumGeometry(viewportWidth, scale), [viewportWidth, scale]);
  const hasSpectrum = scale > 0;

  useEffect(() => {
    if (!hasSpectrum || !viewport.current) return;
    const observer = new ResizeObserver(([entry]) => setViewportWidth(entry.contentRect.width));
    observer.observe(viewport.current);
    return () => observer.disconnect();
  }, [hasSpectrum]);

  if (!sequence) return <div className="wish-sequence" role="status" aria-label={t('loadingMetadata')}><Skeleton className="h-14" /></div>;
  if (sequence.ambiguous) return <p className="wish-sequence wish-sequence-note">{t('sequence.ambiguous')}</p>;
  if (!sequence.scale) return <p className="wish-sequence wish-sequence-note">{t('sequence.empty')}</p>;

  const { fragments } = sequence;
  const pages = Math.ceil(fragments.length / fragmentsPerPage);
  const current = Math.min(page, pages - 1);
  const tickStep = Math.max(5, Math.ceil(scale / Math.max(1, Math.floor(viewportWidth / 52)) / 5) * 5);
  const ticks = [1];
  for (let tick = tickStep; tick < scale - tickStep / 2; tick += tickStep) ticks.push(tick);
  if (scale > 1) ticks.push(scale);

  return <section className="wish-sequence" aria-label={t('sequence.layout')}>
    <div className="wish-sequence-scroll" ref={viewport}>
      <div className="wish-sequence-chart" style={{ minWidth: spectrumMinWidth(scale) }}>
        <div className="wish-sequence-axis" aria-hidden="true">
          {viewportWidth > 0 && ticks.map((tick) => <span key={tick} style={{ left: geometry.x(tick - 1) }}>
            <i /><b>{format.number(tick)}</b>
          </span>)}
        </div>
        <ol>
          {current === 0 && fragments[0].terminal && <SequenceRow fragment={emptyCurrent} geometry={geometry} measured={viewportWidth > 0} items={items} />}
          {fragments.slice(current * fragmentsPerPage, (current + 1) * fragmentsPerPage).map((fragment) => {
            const id = fragment.terminal?.Id;
            return <SequenceRow key={fragment.id} fragment={fragment} geometry={geometry} measured={viewportWidth > 0} items={items}
              label={id ? labels.get(id) : undefined} luckColor={id ? spectrumLuckColor(fragment, poolType, confirmedFiveStarCounts?.get(id)) : undefined} />;
          })}
        </ol>
      </div>
    </div>
    {pages > 1 && <div className="wish-sequence-pages">
      <Button type="button" size="icon-sm" variant="ghost" aria-label={t('previous')} aria-disabled={current === 0} onClick={() => { if (current > 0) setPage(current - 1); }}><ChevronLeft /></Button>
      <span role="status" aria-label={t('page', { page: current + 1, pages })}>{format.number(current + 1)} / {format.number(pages)}</span>
      <Button type="button" size="icon-sm" variant="ghost" aria-label={t('next')} aria-disabled={current === pages - 1} onClick={() => { if (current < pages - 1) setPage(current + 1); }}><ChevronRight /></Button>
    </div>}
  </section>;
}

function SequenceRow({ fragment, geometry, measured, items, label, luckColor }: {
  fragment: WishFragment; geometry: SpectrumGeometry; measured: boolean; items: WishMetadata['items']; label?: FiveStarLabel; luckColor?: string;
}) {
  const t = useTranslations('wish');
  const id = useId();
  const [selection, setActive] = useState(0);
  const [tip, setTip] = useState<{ index: number; x: number; y: number; below: boolean }>();
  const plot = useRef<SVGSVGElement>(null);
  const { terminal, pulls } = fragment;
  const item = terminal && items.get(terminal.ItemId);
  const name = item?.name ?? (terminal ? t('unknownItem', { id: String(terminal.ItemId) })
    : t(fragment.startsAtArchiveEdge ? 'sequence.noFive' : 'sequence.open'));
  const active = Math.min(selection, pulls.length - 1);
  const hover = tip && tip.index < pulls.length ? tip : undefined;
  const showTooltip = hover !== undefined;

  useEffect(() => {
    if (!showTooltip) return;
    const hide = () => setTip(undefined);
    const dismissOutside = (event: globalThis.PointerEvent) => {
      if (event.target instanceof Node && !plot.current?.parentElement?.contains(event.target)) hide();
    };
    window.addEventListener('scroll', hide, true);
    window.addEventListener('resize', hide);
    window.addEventListener('pointerdown', dismissOutside);
    return () => {
      window.removeEventListener('scroll', hide, true);
      window.removeEventListener('resize', hide);
      window.removeEventListener('pointerdown', dismissOutside);
    };
  }, [showTooltip]);

  function pointAt(index: number, rect: DOMRect) {
    const below = rect.top < 120;
    setTip({ index, x: rect.left + geometry.x(index) * rect.width / geometry.width, y: below ? rect.bottom : rect.top, below });
  }

  function previewPointer(event: PointerEvent<HTMLDivElement>) {
    if (!plot.current) return;
    const rect = plot.current.getBoundingClientRect();
    const overTrack = event.clientY >= rect.top && event.clientY < rect.bottom && rect.width > 0;
    const index = overTrack ? geometry.indexAt((event.clientX - rect.left) * geometry.width / rect.width, pulls.length) : null;
    if (index === null || pulls[index].rarity !== 4) setTip(undefined);
    else if (index !== tip?.index) pointAt(index, rect);
  }

  function navigate(event: KeyboardEvent<HTMLDivElement>) {
    const svg = plot.current;
    if (event.key === 'Escape') {
      setTip(undefined);
      return;
    }
    if (!svg || !['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const last = pulls.length - 1;
    const next = event.key === 'Home' ? 0 : event.key === 'End' ? last
      : Math.max(0, Math.min(last, active + (event.key === 'ArrowLeft' ? -1 : 1)));
    setActive(next);
    const scroll = svg.closest('.wish-sequence-scroll');
    const rect = svg.getBoundingClientRect();
    const center = rect.left + geometry.x(next) * rect.width / geometry.width;
    const visible = scroll?.getBoundingClientRect();
    if (scroll && visible && (center < visible.left || center >= visible.right)) {
      scroll.scrollLeft += center - (visible.left + visible.width / 2);
      setTip(undefined);
    } else {
      pointAt(next, rect);
    }
  }

  return <li className="wish-sequence-row" data-empty={pulls.length === 0 || undefined} data-luck={luckColor ? true : undefined}
    style={luckColor ? { '--wish-luck-base': luckColor } as CSSProperties : undefined}>
    <div className="wish-sequence-item">
      <SequenceIcon item={item} />
      <span className="wish-sequence-identity">
        <strong title={name}>{name}</strong>
        {(fragment.startsAtArchiveEdge || fragment.unknown > 0) && <small>
          {[fragment.startsAtArchiveEdge && t('sequence.edge'), fragment.unknown > 0 && t('sequence.unknownInFragment', { count: fragment.unknown })].filter(Boolean).join(' · ')}
        </small>}
      </span>
      {label?.guaranteed ? <span className="wish-sequence-flag">{t('guaranteed')}</span> : label?.featured ? <span className="wish-sequence-flag">{t('featured')}</span> : null}
      <span className="wish-sequence-count">{t.rich('sequence.count', {
        count: pulls.length,
        number: (content) => <span className="wish-sequence-count-number">{content}</span>,
        unit: (content) => <span className="wish-sequence-count-unit">{content}</span>,
      })}</span>
    </div>
    <div className="wish-sequence-track" role={pulls.length ? 'group' : undefined} tabIndex={pulls.length ? 0 : undefined}
      aria-label={pulls.length ? t('sequence.track', { name, count: pulls.length, four: fragment.fourStars }) : undefined}
      aria-describedby={pulls.length ? `${id}-help ${id}-active` : undefined}
      onKeyDown={navigate} onBlur={() => setTip(undefined)}
      onPointerMove={(event) => { if (event.pointerType === 'mouse') previewPointer(event); }}
      onPointerUp={(event) => { if (event.pointerType === 'touch') previewPointer(event); }}
      onPointerLeave={(event) => { if (event.pointerType === 'mouse') setTip(undefined); }}>
      {measured && <SpectrumTrack plot={plot} geometry={geometry} pulls={pulls} />}
      {pulls.length > 0 && <span className="wish-sequence-marker" data-hover={showTooltip} style={{ left: geometry.x(hover?.index ?? active) }} />}
    </div>
    {pulls.length > 0 && <>
      <span id={`${id}-help`} className="sr-only">{t('sequence.keys')}</span>
      <span id={`${id}-active`} className="sr-only" aria-live="polite">
        <SequencePullInfo pull={pulls[active]} index={active} items={items} textOnly />
      </span>
    </>}
    {hover && createPortal(<div className="wish-sequence-tooltip" aria-hidden="true" data-below={hover.below} style={{ '--tip-x': `${hover.x}px`, top: hover.y } as CSSProperties}>
      <SequencePullInfo pull={pulls[hover.index]} index={hover.index} items={items} />
    </div>, document.body)}
  </li>;
}

const SpectrumTrack = memo(function SpectrumTrack({ plot, geometry, pulls }: {
  plot: Ref<SVGSVGElement>; geometry: SpectrumGeometry; pulls: readonly SequencePull[];
}) {
  const terminal = pulls.at(-1)?.rarity === 5;
  const endX = geometry.x(pulls.length - 1);
  return <svg ref={plot} viewBox={`0 0 ${geometry.width} ${spectrumHeight}`} aria-hidden="true" focusable="false">
    <line className="wish-spectrum-baseline" x1={spectrumPadding} x2={geometry.width - spectrumPadding} y1={centerY} y2={centerY} />
    {pulls.length > 1 && <line className="wish-spectrum-recorded" x1={spectrumPadding} x2={endX} y1={centerY} y2={centerY} />}
    {terminal && <g className="wish-spectrum-halo" transform={`translate(${endX} ${centerY})`}>
      <circle r="9" opacity=".10" />
      <circle r="7" opacity=".18" />
    </g>}
    {pulls.map(({ rarity, record }, index) => rarity !== 5 && <SpectrumMark key={record.Id} rarity={rarity} x={geometry.x(index)} step={geometry.markerStep} />)}
    {terminal && <SpectrumMark rarity={5} x={endX} step={geometry.markerStep} />}
  </svg>;
});

function SpectrumMark({ rarity, x, step }: { rarity: SequenceRarity; x: number; step: number }) {
  switch (rarity) {
    case 3:
      return <circle data-rarity={rarity} cx={x} cy={centerY} r={Math.min(1.2, step * 0.32)} />;
    case 4: {
      const width = Math.min(2.8, step * 0.72);
      return <rect data-rarity={rarity} x={x - width / 2} y={centerY - rankFourHeight / 2} width={width} height={rankFourHeight} rx={width / 2} />;
    }
    case 5:
      return <g transform={`translate(${x} ${centerY})`}>
        <path data-rarity={rarity} d="M0 -6 Q1.4 -1.4 6 0 Q1.4 1.4 0 6 Q-1.4 1.4 -6 0 Q-1.4 -1.4 0 -6 Z" />
      </g>;
    default:
      return <circle data-rarity={rarity} cx={x} cy={centerY} r={Math.min(1.8, step * 0.44)} />;
  }
}

function SequenceIcon({ item, eager = false }: { item?: WishItem; eager?: boolean }) {
  const src = item && wishItemImage(item);
  return <span className="wish-sequence-icon" data-rarity={item?.rarity} aria-hidden="true">
    <Sparkles size={15} />
    {src && <WishImage key={src} src={src} eager={eager} />}
  </span>;
}

function SequencePullInfo({ pull, index, items, textOnly = false }: {
  pull: SequencePull; index: number; items: WishMetadata['items']; textOnly?: boolean;
}) {
  const t = useTranslations('wish');
  const format = useFormatter();
  const item = items.get(pull.record.ItemId);
  const name = item?.name ?? t('unknownItem', { id: String(pull.record.ItemId) });
  const rarity = pull.rarity ? t('stars', { count: pull.rarity }) : t('unknownRarity');
  const position = t('sequence.position', { position: index + 1 });
  const time = new Date(pull.record.Time);
  const timestamp = Number.isFinite(time.getTime()) ? `${format.dateTime(time, dateFormat)} UTC` : t('sequence.unknownTime');
  if (textOnly) return <>{position} · {rarity} · {name} · {timestamp}</>;
  return <div className="wish-sequence-pull">
    <SequenceIcon item={item} eager />
    <div>
      <span>{position} · {rarity}</span>
      <strong>{name}</strong>
      <time dateTime={pull.record.Time}>{timestamp}</time>
    </div>
  </div>;
}
