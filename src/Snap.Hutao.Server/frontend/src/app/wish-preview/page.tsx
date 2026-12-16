'use client';

import { useMemo } from 'react';
import { WishViews } from '@/components/wish-views';
import type { WishEvent, WishItem, WishMetadata, WishRecord } from '@/lib/wish-statistics';

const avatars: WishItem[] = [
  { id: 10000002, name: '神里绫华', icon: 'UI_AvatarIcon_Ayaka', rarity: 5, kind: 'avatar' },
  { id: 10000003, name: '琴', icon: 'UI_AvatarIcon_Qin', rarity: 5, kind: 'avatar' },
  { id: 10000022, name: '温迪', icon: 'UI_AvatarIcon_Venti', rarity: 5, kind: 'avatar' },
  { id: 10000030, name: '钟离', icon: 'UI_AvatarIcon_Zhongli', rarity: 5, kind: 'avatar' },
  { id: 10000046, name: '胡桃', icon: 'UI_AvatarIcon_Hutao', rarity: 5, kind: 'avatar' },
  { id: 10000047, name: '枫原万叶', icon: 'UI_AvatarIcon_Kazuha', rarity: 5, kind: 'avatar' },
  { id: 10000049, name: '宵宫', icon: 'UI_AvatarIcon_Yoimiya', rarity: 5, kind: 'avatar' },
  { id: 10000051, name: '优菈', icon: 'UI_AvatarIcon_Eula', rarity: 5, kind: 'avatar' },
  { id: 10000052, name: '雷电将军', icon: 'UI_AvatarIcon_Shougun', rarity: 5, kind: 'avatar' },
  { id: 10000057, name: '荒泷一斗', icon: 'UI_AvatarIcon_Itto', rarity: 5, kind: 'avatar' },
  { id: 10000063, name: '申鹤', icon: 'UI_AvatarIcon_Shenhe', rarity: 5, kind: 'avatar' },
  { id: 10000069, name: '提纳里', icon: 'UI_AvatarIcon_Tighnari', rarity: 5, kind: 'avatar' },
  { id: 10000071, name: '赛诺', icon: 'UI_AvatarIcon_Cyno', rarity: 5, kind: 'avatar' },
  { id: 10000078, name: '艾尔海森', icon: 'UI_AvatarIcon_Alhatham', rarity: 5, kind: 'avatar' },
  { id: 10000084, name: '林尼', icon: 'UI_AvatarIcon_Liney', rarity: 5, kind: 'avatar' },
  { id: 10000096, name: '阿蕾奇诺', icon: 'UI_AvatarIcon_Arlecchino', rarity: 5, kind: 'avatar' },
  { id: 10000032, name: '班尼特', icon: 'UI_AvatarIcon_Bennett', rarity: 4, kind: 'avatar' },
  { id: 10000044, name: '辛焱', icon: 'UI_AvatarIcon_Xinyan', rarity: 4, kind: 'avatar' },
  { id: 10000045, name: '罗莎莉亚', icon: 'UI_AvatarIcon_Rosaria', rarity: 4, kind: 'avatar' },
  { id: 10000048, name: '烟绯', icon: 'UI_AvatarIcon_Feiyan', rarity: 4, kind: 'avatar' },
  { id: 10000050, name: '托马', icon: 'UI_AvatarIcon_Tohma', rarity: 4, kind: 'avatar' },
  { id: 10000055, name: '五郎', icon: 'UI_AvatarIcon_Gorou', rarity: 4, kind: 'avatar' },
  { id: 10000074, name: '莱依拉', icon: 'UI_AvatarIcon_Layla', rarity: 4, kind: 'avatar' },
];

const weapons: WishItem[] = [
  { id: 11501, name: '风鹰剑', icon: 'UI_EquipIcon_Sword_Falcon', rarity: 5, kind: 'weapon' },
  { id: 11502, name: '天空之刃', icon: 'UI_EquipIcon_Sword_Dvalin', rarity: 5, kind: 'weapon' },
  { id: 11503, name: '苍古自由之誓', icon: 'UI_EquipIcon_Sword_Widsith', rarity: 5, kind: 'weapon' },
  { id: 11504, name: '斫峰之刃', icon: 'UI_EquipIcon_Sword_Kunwu', rarity: 5, kind: 'weapon' },
  { id: 11505, name: '磐岩结绿', icon: 'UI_EquipIcon_Sword_Morax', rarity: 5, kind: 'weapon' },
  { id: 11509, name: '雾切之回光', icon: 'UI_EquipIcon_Sword_Narukami', rarity: 5, kind: 'weapon' },
  { id: 11510, name: '波乱月白经津', icon: 'UI_EquipIcon_Sword_Amenoma', rarity: 5, kind: 'weapon' },
  { id: 11511, name: '圣显之钥', icon: 'UI_EquipIcon_Sword_Deshret', rarity: 5, kind: 'weapon' },
  { id: 11512, name: '裁叶萃光', icon: 'UI_EquipIcon_Sword_Ayus', rarity: 5, kind: 'weapon' },
  { id: 11513, name: '静水流涌之辉', icon: 'UI_EquipIcon_Sword_Regalis', rarity: 5, kind: 'weapon' },
  { id: 11514, name: '有乐御簾切', icon: 'UI_EquipIcon_Sword_Needle', rarity: 5, kind: 'weapon' },
  { id: 11515, name: '赦罪', icon: 'UI_EquipIcon_Sword_Estoc', rarity: 5, kind: 'weapon' },
  { id: 11401, name: '西风剑', icon: 'UI_EquipIcon_Sword_Zephyrus', rarity: 4, kind: 'weapon' },
  { id: 11403, name: '祭礼剑', icon: 'UI_EquipIcon_Sword_Fossil', rarity: 4, kind: 'weapon' },
  { id: 11414, name: '天目影打刀', icon: 'UI_EquipIcon_Sword_Bakufu', rarity: 4, kind: 'weapon' },
  { id: 11301, name: '冷刃', icon: 'UI_EquipIcon_Sword_Steel', rarity: 3, kind: 'weapon' },
  { id: 11302, name: '黎明神剑', icon: 'UI_EquipIcon_Sword_Dawn', rarity: 3, kind: 'weapon' },
  { id: 11303, name: '旅行剑', icon: 'UI_EquipIcon_Sword_Traveler', rarity: 3, kind: 'weapon' },
];

type PoolFixture = {
  type: number;
  total: number;
  fiveIntervals: number[];
  fourCount: number;
  pityFour: number;
  featuredCount: number;
  fiveStars: WishItem[];
  fourStars: WishItem[];
  featured: WishItem[];
  offBanner: WishItem[];
};

function createPoolRecords(pool: PoolFixture) {
  const fiveAt = new Map<number, { item: WishItem; confirmedPulls?: number }>();
  let position = 0;
  pool.fiveIntervals.forEach((interval, index) => {
    position += interval;
    const isFeatured = pool.featuredCount > 0
      && (index < pool.featuredCount - (pool.type === 301 ? 2 : 1)
        || index === pool.fiveIntervals.length - 1
        || (pool.type === 301 && index === pool.fiveIntervals.length - 4));
    const item = isFeatured
      ? pool.featured[index % pool.featured.length]
      : pool.offBanner[index % pool.offBanner.length] ?? pool.fiveStars[index % pool.fiveStars.length];
    fiveAt.set(position, { item, confirmedPulls: index > 0 ? interval : undefined });
  });

  const fourAt = new Set<number>();
  if (pool.fourCount > 0) {
    const lastFour = pool.total - pool.pityFour;
    for (let index = 0; index < pool.fourCount; index += 1) {
      let candidate = index === pool.fourCount - 1
        ? lastFour
        : Math.floor((index + 1) * pool.total / pool.fourCount);
      while (fiveAt.has(candidate) || fourAt.has(candidate)) candidate = candidate >= pool.total ? 1 : candidate + 1;
      fourAt.add(candidate);
    }
  }

  const threeStars = weapons.filter((item) => item.rarity === 3);
  const from = Date.UTC(2020, 8, 29);
  const to = Date.UTC(2026, 8, 24);
  return Array.from({ length: pool.total }, (_, index) => {
    const ordinal = index + 1;
    const fiveStar = fiveAt.get(ordinal);
    const item = fiveStar?.item
      ?? (fourAt.has(ordinal)
        ? pool.fourStars[index % pool.fourStars.length]
        : threeStars[index % threeStars.length]);
    const time = new Date(from + (to - from) * index / Math.max(pool.total - 1, 1)).toISOString();
    const itemId = pool.type === 301 && ordinal === position - 29 ? 99999999 : item.id;
    return { ItemId: itemId, GachaType: pool.type, QueryType: pool.type, Time: time, confirmedPulls: fiveStar?.confirmedPulls };
  });
}

const featuredAvatars = avatars.filter((item) => [10000002, 10000046, 10000047, 10000052, 10000063].includes(item.id));
const fiveStarAvatars = avatars.filter((item) => item.rarity === 5);
const featuredWeapons = weapons.filter((item) => [11505, 11509].includes(item.id));
const fiveStarWeapons = weapons.filter((item) => item.rarity === 5);

const fixtures: PoolFixture[] = [
  {
    type: 301,
    total: 5742,
    fiveIntervals: [1, 84, ...Array(82).fill(59), ...Array(10).fill(58), 29, 1, 74, 95],
    fourCount: 906,
    pityFour: 0,
    featuredCount: 64,
    fiveStars: fiveStarAvatars,
    fourStars: avatars.filter((item) => item.rarity === 4),
    featured: featuredAvatars,
    offBanner: fiveStarAvatars.filter((item) => !featuredAvatars.includes(item)),
  },
  {
    type: 302,
    total: 1813,
    fiveIntervals: [1, 80, ...Array(19).fill(56), ...Array(12).fill(55)],
    fourCount: 282,
    pityFour: 6,
    featuredCount: 18,
    fiveStars: fiveStarWeapons,
    fourStars: weapons.filter((item) => item.rarity === 4),
    featured: featuredWeapons,
    offBanner: fiveStarWeapons.filter((item) => !featuredWeapons.includes(item)),
  },
  {
    type: 200,
    total: 1151,
    fiveIntervals: [12, 84, ...Array(14).fill(63), 60, 60],
    fourCount: 178,
    pityFour: 0,
    featuredCount: 0,
    fiveStars: fiveStarAvatars,
    fourStars: weapons.filter((item) => item.rarity === 4),
    featured: [],
    offBanner: fiveStarAvatars,
  },
  {
    type: 500,
    total: 386,
    fiveIntervals: [40, 80, 66, 72],
    fourCount: 58,
    pityFour: 0,
    featuredCount: 2,
    fiveStars: fiveStarAvatars,
    fourStars: [...avatars, ...weapons].filter((item) => item.rarity === 4),
    featured: featuredAvatars,
    offBanner: fiveStarAvatars,
  },
];

function createPreviewData() {
  const confirmedFiveStarCounts = new Map<string, number>();
  const generated = fixtures.flatMap(createPoolRecords)
    .sort((a, b) => Date.parse(a.Time) - Date.parse(b.Time))
    .map(({ confirmedPulls, ...record }, index): WishRecord => {
      const id = String(index + 1);
      if (confirmedPulls !== undefined) confirmedFiveStarCounts.set(id, confirmedPulls);
      return { ...record, Id: id };
    })
    .reverse();
  const items = new Map([...avatars, ...weapons].map((item) => [item.id, item]));
  const featuredFourStars = avatars.filter((item) => item.rarity === 4).slice(0, 4).map((item) => item.id);
  const events: WishEvent[] = fixtures.filter(({ type }) => type !== 200).map((pool) => ({
    name: pool.type === 301 ? '苍海之约' : pool.type === 302 ? '神铸赋形' : '集录祈愿·蒙德',
    version: '5.8',
    from: Date.UTC(2020, 0, 1),
    to: Date.UTC(2027, 0, 1),
    type: pool.type,
    featured: pool.featured.map((item) => item.id),
    featuredFourStars,
  }));
  return { records: generated, metadata: { items, events } satisfies WishMetadata, confirmedFiveStarCounts };
}

export default function WishPreviewPage() {
  const data = useMemo(() => createPreviewData(), []);
  return <main className="wish-preview">
    <header className="wish-preview-heading">
      <div><h1>祈愿记录界面预览</h1><p>展示数据为虚拟档案，卡池与抽数仅用于界面演示。</p></div>
      <strong>虚拟 UID · 804215736</strong>
    </header>
    <WishViews records={data.records} metadata={data.metadata} metadataLoading={false}
      layoutPrefix="hutao-wish-preview-layout-" confirmedFiveStarCounts={data.confirmedFiveStarCounts}
      capturingRadiance={{ availability: 'IncompleteHistory', counter: 3, guaranteed: false, nextFiveStarFeaturedPercent: 100 }} />
  </main>;
}
