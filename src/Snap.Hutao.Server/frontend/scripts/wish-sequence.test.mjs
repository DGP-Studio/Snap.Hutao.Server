import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import { performance } from 'node:perf_hooks';
import { test } from 'node:test';

// The Next bundler supplies extensionless TypeScript resolution in the app.
const hooks = registerHooks({
  resolve(specifier, context, next) {
    return next(specifier === './wish-statistics' && context.parentURL?.endsWith('/wish-sequence.ts') ? `${specifier}.ts` : specifier, context);
  },
});
const { buildWishSequences, spectrumGeometry, spectrumLuckColor, spectrumPadding } = await import('../src/lib/wish-sequence.ts');
hooks.deregister();

const items = new Map([3, 4, 5, 9].map((id) => [id, { id, rarity: id }]));
const at = '2025-01-01T00:00:00Z';
const wish = (id, ItemId, GachaType = 301) => ({
  Id: String(9007199254740993n + BigInt(id)), ItemId, GachaType, QueryType: GachaType === 400 ? 301 : GachaType, Time: at,
});

test('orders long IDs within a second and splits newest-first fragments using shared character pity', () => {
  const records = [wish(5, 5, 400), wish(3, 5, 400), wish(0, 3), wish(2, 4), wish(1, 5, 302), wish(4, 5), wish(6, 3)];
  const pools = buildWishSequences(records, items);
  const character = pools.get(301);
  assert.deepEqual(character.fragments.map(({ pulls }) => pulls.map(({ rarity }) => rarity)), [[3], [5], [5], [3, 4, 5]]);
  assert.deepEqual(character.fragments.map(({ startsAtArchiveEdge }) => startsAtArchiveEdge), [false, false, false, true]);
  assert.equal(character.fragments[0].terminal, undefined);
  assert.equal(character.fragments[2].terminal.Id, wish(4, 5).Id);
  assert.equal(character.scale, 3);
  assert.equal(pools.get(302).fragments[0].terminal.Id, wish(1, 5, 302).Id);
});

test('deduplicates identical records, detects conflicts and keeps unknown rarity distinct', () => {
  const unknown = wish(100, 9);
  const records = [wish(101, 5), unknown, { ...unknown }, wish(98, 3, 200), wish(98, 4, 302)];
  const pools = buildWishSequences(records, items);
  const [fragment] = pools.get(301).fragments;
  assert.deepEqual(fragment.pulls.map(({ rarity }) => rarity), [0, 5]);
  assert.equal(fragment.unknown, 1);
  assert.equal(fragment.startsAtArchiveEdge, true);
  assert.equal(pools.get(200).ambiguous, true);
  assert.equal(pools.get(302).ambiguous, true);
  assert.equal(pools.get(500).scale, 0);
  assert.equal(buildWishSequences([{ ...unknown, Id: 'invalid' }], items).get(301).ambiguous, true);
});

test('retains every observed position beyond common banner scales and uses matching hit geometry', () => {
  const records = Array.from({ length: 95 }, (_, index) => wish(index * 11, index === 94 ? 5 : index === 2 ? 4 : 3));
  const { fragments: [{ pulls }], scale } = buildWishSequences(records, items).get(301);
  assert.equal(scale, 95);
  assert.equal(pulls.at(-1).rarity, 5);
  for (const width of [251, 420, 640.5]) {
    const geometry = spectrumGeometry(width, scale);
    assert.equal(geometry.x(0), spectrumPadding);
    assert.ok(Math.abs(geometry.x(scale - 1) - (geometry.width - spectrumPadding)) < 1e-9);
    assert.ok(geometry.markerStep >= 3);
    for (const index of [0, 2, 94]) {
      assert.equal(geometry.indexAt(geometry.x(index), pulls.length), index);
    }
    assert.equal(geometry.indexAt(geometry.x(94), 10), null);
  }
  const single = spectrumGeometry(320, 1);
  assert.equal(single.indexAt(single.x(0), 1), 0);
  assert.equal(single.indexAt(single.x(0), 0), null);
  assert.equal(single.indexAt(160, 1), null);
});

test('interpolates character colors only when the completed fragment count is confirmed', () => {
  function fragmentOf(length) {
    const recent = Array.from({ length }, (_, index) => wish(index + 1, index === length - 1 ? 5 : 9));
    return buildWishSequences([wish(0, 5), ...recent], items).get(301).fragments[0];
  }
  assert.equal(spectrumLuckColor(fragmentOf(1), 301, 1), '#389A79');
  assert.equal(spectrumLuckColor(fragmentOf(45), 400, 45), 'color-mix(in oklch, #65A88E, #A3B49B 50.00%)');
  assert.equal(spectrumLuckColor(fragmentOf(76), 301, 76), '#B8B1A0');
  assert.equal(spectrumLuckColor(fragmentOf(90), 301, 90), '#BD6564');
  assert.equal(spectrumLuckColor(fragmentOf(95), 301, 95), '#BD6564');
  const confirmed = fragmentOf(45);
  assert.equal(spectrumLuckColor(confirmed, 302, 45), undefined);
  assert.equal(spectrumLuckColor(confirmed, 200, 45), undefined);
  assert.equal(spectrumLuckColor(confirmed, 500, 45), undefined);
  assert.equal(spectrumLuckColor(confirmed, 301, undefined), undefined);
  assert.equal(spectrumLuckColor(confirmed, 301, 46), undefined);
  assert.equal(spectrumLuckColor({ ...confirmed, startsAtArchiveEdge: true }, 301, 45), undefined);
  assert.equal(spectrumLuckColor({ ...confirmed, terminal: undefined }, 301, 45), undefined);
});

if (process.env.HUTAO_WISH_SEQUENCE_BENCH === '1') {
  for (const size of [1000, 10_000, 50_000]) {
    const records = Array.from({ length: size }, (_, index) => wish(index, index % 67 === 0 ? 5 : index % 10 === 0 ? 4 : 3)).reverse();
    for (let run = 0; run < 5; run += 1) buildWishSequences(records, items);
    const times = Array.from({ length: 30 }, () => {
      const start = performance.now();
      buildWishSequences(records, items);
      return performance.now() - start;
    }).sort((a, b) => a - b);
    console.log(`${size} records, build p95 ${times[Math.ceil(times.length * .95) - 1].toFixed(2)} ms (30 runs)`);
  }
}
