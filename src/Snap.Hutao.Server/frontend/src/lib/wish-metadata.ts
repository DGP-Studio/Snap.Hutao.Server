import { matchWishEvents, type WishEvent, type WishItem, type WishMetadata, type WishRecord } from './wish-statistics';

type Manifest = { versions: Record<string, string>; checkedAt: number };
type CachedFile<T> = { version: string; data: T };
type ItemSource = { Id: number; Name: string; Icon: string; Quality?: number; RankLevel?: number };
type EventSource = {
  Name: string; Version: string; Banner?: string; From: string; To: string; Type: number;
  UpOrangeList: number[]; UpPurpleList: number[];
};

export const metadataRefreshInterval = 6 * 60 * 60 * 1000;
const metadataOrigin = 'https://hutao-metadata-pages.snapgenshin.cn/Genshin';
const imageOrigin = 'https://static-tiny.snapgenshin.cn';
const bannerOrigins = new Set([
  'https://sdk.hoyoverse.com',
  'https://sdk-webstatic.mihoyo.com',
  'https://upload-bbs.mihoyo.com',
  'https://upload-bbs.miyoushe.com',
]);
const storeName = 'metadata';
const memory = new Map<string, unknown>();
const manifestRequests = new Map<string, Promise<Manifest | undefined>>();
const fileRequests = new Map<string, Promise<unknown>>();
let database: Promise<IDBDatabase | undefined> | undefined;

function openCache() {
  database ??= new Promise((resolve) => {
    try {
      const request = indexedDB.open('hutao-wish-metadata', 1);
      request.onupgradeneeded = () => request.result.createObjectStore(storeName);
      request.onerror = request.onblocked = () => resolve(undefined);
      request.onsuccess = () => {
        request.result.onversionchange = () => request.result.close();
        resolve(request.result);
      };
    } catch {
      resolve(undefined);
    }
  });
  return database;
}

async function readCache<T>(key: string): Promise<T | undefined> {
  if (memory.has(key)) return memory.get(key) as T;
  const cache = await openCache();
  if (!cache) return undefined;
  try {
    const value = await new Promise<T | undefined>((resolve) => {
      const request = cache.transaction(storeName).objectStore(storeName).get(key);
      request.onsuccess = () => resolve(request.result as T | undefined);
      request.onerror = () => resolve(undefined);
    });
    if (!memory.has(key) && value !== undefined) memory.set(key, value);
    return memory.get(key) as T | undefined;
  } catch {
    return undefined;
  }
}

async function writeCache(key: string, value: unknown) {
  memory.set(key, value);
  const cache = await openCache();
  if (!cache) return;
  try {
    await new Promise<void>((resolve) => {
      const transaction = cache.transaction(storeName, 'readwrite');
      transaction.oncomplete = transaction.onabort = () => resolve();
      transaction.objectStore(storeName).put(value, key);
    });
  } catch {
    // The current document can continue using its in-memory copy.
  }
}

async function readJson<T>(locale: string, file: string, cache: RequestCache): Promise<T> {
  for (let attempt = 0; attempt < 2; attempt += 1) {
    let response: Response;
    try {
      response = await fetch(`${metadataOrigin}/${locale}/${file}.json`, {
        cache, credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(12_000),
      });
    } catch (error) {
      if (attempt === 1) throw error;
      await new Promise((resolve) => window.setTimeout(resolve, 300));
      continue;
    }

    if (response.ok) {
      try {
        return await response.json() as T;
      } catch (error) {
        if (attempt === 1) throw error;
      }
    } else if (attempt === 1 || (response.status !== 429 && response.status < 500)) {
      throw new Error('Metadata request failed');
    }
    await new Promise((resolve) => window.setTimeout(resolve, 300));
  }
  throw new Error('Metadata request failed');
}

async function refreshManifest(locale: string) {
  const key = `${locale}/Meta`;
  const cached = await readCache<Manifest>(key);
  if (cached && Date.now() - cached.checkedAt < metadataRefreshInterval) return cached;
  let request = manifestRequests.get(locale);
  if (!request) {
    request = readJson<Record<string, string>>(locale, 'Meta', 'no-cache').then(async (versions) => {
      if (typeof versions?.GachaEvent !== 'string' || typeof versions?.Weapon !== 'string') return cached;
      const manifest = { versions, checkedAt: Date.now() };
      await writeCache(key, manifest);
      return manifest;
    }).catch(() => cached).finally(() => manifestRequests.delete(locale));
    manifestRequests.set(locale, request);
  }
  return request;
}

async function getFile<T>(locale: string, path: string, manifest: Manifest | undefined, project: (data: unknown) => T) {
  const key = `${locale}/${path}`;
  const cached = await readCache<CachedFile<T>>(key);
  if (!manifest) return cached?.data;
  const version = Object.hasOwn(manifest.versions, path) ? manifest.versions[path] : undefined;
  if (typeof version !== 'string') return undefined;
  if (cached?.version === version) return cached.data;

  const requestKey = `${key}/${version}`;
  let request = fileRequests.get(requestKey);
  if (!request) {
    request = readJson(locale, path, 'reload').then(async (source) => {
      const data = project(source);
      await writeCache(key, { version, data });
      return data;
    }).catch(() => cached?.data).finally(() => fileRequests.delete(requestKey));
    fileRequests.set(requestKey, request);
  }
  return request as Promise<T | undefined>;
}

export function wishBannerUrl(value: string | undefined) {
  if (!value) return undefined;
  try {
    const url = new URL(value);
    if (url.protocol === 'https:' && bannerOrigins.has(url.origin) && !url.username && !url.password) return url.href;
  } catch {
    // Old event records can omit the banner URL.
  }
}

function projectItem(source: ItemSource, kind: WishItem['kind']) {
  const rarity = kind === 'avatar' ? source?.Quality : source?.RankLevel;
  if (rarity !== 3 && rarity !== 4 && rarity !== 5) return undefined;
  if (!Number.isSafeInteger(source.Id) || typeof source.Name !== 'string') return undefined;
  const icon = typeof source.Icon === 'string' && /^[A-Za-z0-9_]+$/.test(source.Icon) ? source.Icon : '';
  return { id: source.Id, name: source.Name, icon, rarity, kind };
}

function projectEvents(data: unknown): WishEvent[] {
  return (data as EventSource[]).flatMap((event) => {
    const offset = /(?:Z|[+-]\d{2}:\d{2})$/i;
    const from = Date.parse(event.From);
    const to = Date.parse(event.To);
    if (!offset.test(event.From) || !offset.test(event.To) || !Number.isFinite(from) || !Number.isFinite(to) || from > to
      || typeof event.Name !== 'string' || typeof event.Version !== 'string' || !Number.isInteger(event.Type)
      || !Array.isArray(event.UpOrangeList) || !Array.isArray(event.UpPurpleList)) {
      return [];
    }
    return [{
      name: event.Name, version: event.Version, banner: wishBannerUrl(event.Banner), from, to, type: event.Type,
      featured: event.UpOrangeList.filter((id) => Number.isSafeInteger(id) && id > 0),
      featuredFourStars: event.UpPurpleList.filter((id) => Number.isSafeInteger(id) && id > 0),
    }];
  });
}

async function loadCatalog(locale: string, records: readonly WishRecord[], signal: AbortSignal, manifest?: Manifest): Promise<WishMetadata> {
  signal.throwIfAborted();
  const [events = [], weapons = []] = await Promise.all([
    getFile(locale, 'GachaEvent', manifest, projectEvents),
    getFile(locale, 'Weapon', manifest, (data) => (data as ItemSource[]).map((item) => projectItem(item, 'weapon'))),
  ]);
  signal.throwIfAborted();
  const items = new Map<number, WishItem>();
  for (const item of weapons) {
    if (item) items.set(item.id, item);
  }
  const itemIds = new Set(records.map((record) => record.ItemId));
  const matchEvent = matchWishEvents(events);
  const visited = new Set<WishEvent>();
  for (const record of records) {
    const event = matchEvent(record);
    if (!event || visited.has(event)) continue;
    visited.add(event);
    for (const id of event.featured) itemIds.add(id);
    for (const id of event.featuredFourStars) itemIds.add(id);
  }
  const avatarIds = Array.from(itemIds).filter((id) => id >= 10_000_000 && id <= 99_999_999 && Number.isInteger(id));
  for (let index = 0; index < avatarIds.length; index += 8) {
    const batch = await Promise.all(avatarIds.slice(index, index + 8).map((id) =>
      getFile(locale, `Avatar/${id}`, manifest, (data) => {
        const avatar = projectItem(data as ItemSource, 'avatar');
        if (avatar?.id !== id) throw new Error('Unexpected avatar ID');
        return avatar;
      })));
    signal.throwIfAborted();
    for (const item of batch) {
      if (item) items.set(item.id, item);
    }
  }
  return { items, events };
}

export async function loadWishMetadata(
  locale: string, records: readonly WishRecord[], onCached: (metadata: WishMetadata) => void, signal: AbortSignal,
) {
  const language = locale === 'zh-CN' ? 'CHS' : 'EN';
  const pendingManifest = refreshManifest(language);
  const cached = await loadCatalog(language, records, signal);
  if (cached.events.length || cached.items.size) onCached(cached);
  const manifest = await pendingManifest;
  return manifest ? loadCatalog(language, records, signal, manifest) : cached;
}

export function wishItemImage(item: WishItem) {
  if (item.icon) {
    const folder = item.kind === 'avatar' ? 'AvatarIcon' : 'EquipIcon';
    return `${imageOrigin}/${folder}/${item.icon}.png`;
  }
}
