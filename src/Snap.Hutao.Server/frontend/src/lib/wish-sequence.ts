import { pools, wishPoolType, type WishMetadata, type WishRecord } from './wish-statistics';

export type SequenceRarity = 0 | 3 | 4 | 5;
export type SequencePull = { record: WishRecord; rarity: SequenceRarity };
export type WishFragment = {
  id: string;
  pulls: SequencePull[];
  terminal?: WishRecord;
  startsAtArchiveEdge: boolean;
  fourStars: number;
  unknown: number;
};
export type WishSequence = { fragments: WishFragment[]; scale: number; ambiguous: boolean };

type OrderedWish = { id: bigint; record: WishRecord };
const characterLuckStops = [
  { pulls: 1, color: '#389A79' },
  { pulls: 30, color: '#65A88E' },
  { pulls: 60, color: '#A3B49B' },
  { pulls: 76, color: '#B8B1A0' },
  { pulls: 85, color: '#CE8C81' },
  { pulls: 90, color: '#BD6564' },
];

// The API pages by original numeric ID, as does the desktop archive. An ID establishes
// order, but cannot prove a complete interval or identify the position of a missing pull.
export function buildWishSequences(records: readonly WishRecord[], items: WishMetadata['items']) {
  const grouped = new Map<number, OrderedWish[]>(pools.map(({ type }) => [type, []]));
  const seen = new Map<bigint, WishRecord>();
  const ambiguous = new Set<number>();
  for (const record of records) {
    const type = wishPoolType(record.GachaType);
    if (!/^-?[1-9]\d*$/.test(record.Id)) {
      ambiguous.add(type);
      continue;
    }
    const id = BigInt(record.Id);
    const previous = seen.get(id);
    if (previous) {
      if (previous.ItemId !== record.ItemId || previous.GachaType !== record.GachaType
          || previous.QueryType !== record.QueryType || previous.Time !== record.Time) {
        ambiguous.add(type);
        ambiguous.add(wishPoolType(previous.GachaType));
      }
      continue;
    }
    seen.set(id, record);
    grouped.get(type)?.push({ id, record });
  }

  const result = new Map<number, WishSequence>();
  for (const [type, ordered] of grouped) {
    const sequence: WishSequence = { fragments: [], scale: 0, ambiguous: ambiguous.has(type) };
    result.set(type, sequence);
    if (sequence.ambiguous) continue;

    ordered.sort((a, b) => a.id < b.id ? -1 : 1);
    let pulls: SequencePull[] = [];
    let fourStars = 0;
    let unknown = 0;
    function appendFragment(terminal?: WishRecord) {
      sequence.fragments.push({ id: pulls[0].record.Id, pulls, terminal, startsAtArchiveEdge: !sequence.fragments.length, fourStars, unknown });
      sequence.scale = Math.max(sequence.scale, pulls.length);
      pulls = [];
      fourStars = 0;
      unknown = 0;
    }

    for (const { record } of ordered) {
      const rank = items.get(record.ItemId)?.rarity;
      const rarity = rank === 3 || rank === 4 || rank === 5 ? rank : 0;
      pulls.push({ record, rarity });
      if (rarity === 4) fourStars += 1;
      if (rarity === 0) unknown += 1;
      if (rarity === 5) appendFragment(record);
    }
    if (pulls.length) appendFragment();
    sequence.fragments.reverse();
  }
  return result;
}

export function spectrumLuckColor(fragment: WishFragment, poolType: number, confirmedPulls: number | undefined) {
  // The archive can identify consecutive saved five-stars, but only its source can attest to coverage.
  if (wishPoolType(poolType) !== 301 || !fragment.terminal || fragment.startsAtArchiveEdge
      || confirmedPulls !== fragment.pulls.length) return undefined;

  const end = characterLuckStops.findIndex(({ pulls }) => confirmedPulls <= pulls);
  if (end < 0) return characterLuckStops[characterLuckStops.length - 1].color;
  const upper = characterLuckStops[end];
  if (end === 0 || confirmedPulls === upper.pulls) return upper.color;
  const lower = characterLuckStops[end - 1];
  const weight = (confirmedPulls - lower.pulls) / (upper.pulls - lower.pulls) * 100;
  return `color-mix(in oklch, ${lower.color}, ${upper.color} ${weight.toFixed(2)}%)`;
}

export const spectrumHeight = 20;
export const spectrumPadding = 9;

export function spectrumMinWidth(scale: number) {
  return 2 * spectrumPadding + Math.max(0, scale - 1) * 3;
}

export function spectrumGeometry(viewportWidth: number, scale: number) {
  const width = Math.max(viewportWidth, spectrumMinWidth(scale));
  const step = scale > 1 ? (width - 2 * spectrumPadding) / (scale - 1) : 0;
  const markerStep = step || 8;
  return {
    width,
    markerStep,
    x: (index: number) => spectrumPadding + index * step,
    indexAt(offset: number, length: number) {
      if (length === 0) return null;
      if (step === 0) return Math.abs(offset - spectrumPadding) <= 6 ? 0 : null;
      const index = Math.round((offset - spectrumPadding) / step);
      return index >= 0 && index < length ? index : null;
    },
  };
}
