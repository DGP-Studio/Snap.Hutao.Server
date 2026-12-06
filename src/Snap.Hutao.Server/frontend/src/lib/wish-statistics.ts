export type WishRecord = {
  Id: string;
  ItemId: number;
  GachaType: number;
  QueryType: number;
  Time: string;
};

export type WishItem = { id: number; name: string; rarity: number; icon: string; kind: 'avatar' | 'weapon' };
export type WishEvent = {
  name: string;
  version: string;
  banner?: string;
  from: number;
  to: number;
  type: number;
  featured: readonly number[];
  featuredFourStars: readonly number[];
};
export type WishMetadata = { items: ReadonlyMap<number, WishItem>; events: readonly WishEvent[] };

export const pools = [
  { type: 301, name: 'character', limit: 90 },
  { type: 302, name: 'weapon', limit: 80 },
  { type: 500, name: 'chronicled', limit: 90 },
  { type: 200, name: 'standard', limit: 90 },
] as const;

type FiveStar = {
  record: WishRecord;
  pulls: number | null;
  featured?: boolean;
  guaranteed: boolean;
};
type ItemCount = { item: WishItem; count: number };
type EventCount = { event: WishEvent; total: number; items: Map<number, ItemCount> };

function createPool(pool: (typeof pools)[number]) {
  return {
    ...pool,
    total: 0,
    lastFive: 0,
    lastFour: 0,
    lastUnknown: 0,
    five: [] as FiveStar[],
    four: 0,
    three: 0,
    unknown: 0,
    previousFeatured: undefined as boolean | undefined,
    lastFeatured: 0,
    featuredPulls: [] as number[],
    missingFeatured: false,
  };
}

function countItem(counts: Map<number, ItemCount>, item: WishItem) {
  const entry = counts.get(item.id);
  if (entry) entry.count += 1;
  else counts.set(item.id, { item, count: 1 });
}

export function sortedCounts(items: ReadonlyMap<number, ItemCount>) {
  return Array.from(items.values()).sort((a, b) => b.item.rarity - a.item.rarity || b.count - a.count || a.item.id - b.item.id);
}

export function matchWishEvents(events: readonly WishEvent[]) {
  const eventsByType = new Map<number, WishEvent[]>();
  for (const event of events) {
    const events = eventsByType.get(event.type) ?? [];
    events.push(event);
    eventsByType.set(event.type, events);
  }
  return (record: WishRecord) => {
    const time = Date.parse(record.Time);
    return eventsByType.get(record.GachaType)?.find((event) => event.from <= time && time <= event.to);
  };
}

// The archive arrives newest first, in exact ID order even for records within the same second.
export function summarizeWishes(records: readonly WishRecord[], metadata: WishMetadata) {
  const summaries = pools.map(createPool);
  const poolByType = new Map<number, ReturnType<typeof createPool>>(summaries.map((pool) => [pool.type, pool]));
  poolByType.set(400, summaries[0]);
  const matchEvent = matchWishEvents(metadata.events);

  const history = new Map<WishEvent, EventCount>();
  const inventory = new Map<number, ItemCount>();
  let missingItems = 0;
  let unmatchedEvents = 0;

  for (let index = records.length - 1; index >= 0; index -= 1) {
    const record = records[index];
    const item = metadata.items.get(record.ItemId);
    const pool = poolByType.get(record.GachaType);
    const isEventWish = record.GachaType !== 100 && record.GachaType !== 200;
    const event = matchEvent(record);
    if (event) {
      const group = history.get(event) ?? { event, total: 0, items: new Map() };
      group.total += 1;
      if (item) countItem(group.items, item);
      history.set(event, group);
    } else if (isEventWish) {
      unmatchedEvents += 1;
    }

    if (item) countItem(inventory, item);
    else missingItems += 1;
    if (!pool) continue;

    pool.total += 1;
    if (!item) {
      pool.unknown += 1;
      pool.lastUnknown = pool.total;
      pool.previousFeatured = undefined;
    } else if (item.rarity === 5) {
      const featured = event?.featured.includes(item.id);
      const pulls = pool.lastUnknown > pool.lastFive ? null : pool.total - pool.lastFive;
      pool.five.push({ record, pulls, featured, guaranteed: featured === true && pool.previousFeatured === false });
      pool.lastFive = pool.total;
      pool.previousFeatured = featured;
      if (isEventWish && featured === undefined) pool.missingFeatured = true;
      if (featured) {
        pool.featuredPulls.push(pool.total - pool.lastFeatured);
        pool.lastFeatured = pool.total;
      }
    } else if (item.rarity === 4) {
      pool.four += 1;
      pool.lastFour = pool.total;
    } else {
      pool.three += 1;
    }
  }

  return {
    pools: summaries.map((pool) => {
      const pity = (last: number) => pool.total === 0 || pool.lastUnknown > last
        ? null : { count: pool.total - last, known: last !== 0 };
      return {
        ...pool,
        fivePity: pity(pool.lastFive),
        fourPity: pity(pool.lastFour),
        average: pool.unknown || !pool.five.length ? null : pool.five.reduce((sum, item) => sum + (item.pulls ?? 0), 0) / pool.five.length,
        featuredAverage: pool.unknown || pool.missingFeatured || !pool.featuredPulls.length
          ? null : pool.featuredPulls.reduce((sum, count) => sum + count, 0) / pool.featuredPulls.length,
        five: pool.five.reverse(),
      };
    }),
    history: Array.from(history.values()).sort((a, b) => b.event.from - a.event.from || a.event.type - b.event.type),
    inventory: sortedCounts(inventory),
    missingItems,
    unmatchedEvents,
  };
}
