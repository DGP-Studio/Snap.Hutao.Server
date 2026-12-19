const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const http = require('node:http');
const path = require('node:path');
const { chromium } = require('playwright');

const output = process.env.HUTAO_PORTAL_TEST_OUT
  ? path.resolve(process.env.HUTAO_PORTAL_TEST_OUT)
  : path.resolve(__dirname, '../../frontend/out');
const artifacts = path.resolve(__dirname, '../../../../output/playwright');
const docs = '/doc/index.html';
const auth = '/api/web/auth';
const account = '/api/web/account';
const ua = '/admin/user-agent/api';
const users = '/api/web/maintenance/users';
const bulkGrant = '/api/web/maintenance/user-activity/benefit-grants';
const licenseQueue = '/api/web/maintenance/developer-licenses';
const desktopManagement = '/api/web/maintenance/desktop-applications';
const developerApplications = account + '/developer-applications';
const developerClientId = '4fa55465-4cf3-4d4e-a1d0-23f32a2fe2e1';
const desktopGrants = account + '/desktop-applications';
const desktopRequest = 'p'.repeat(43);
const desktopApprovalRequest = 'v3_' + 'q'.repeat(43);
const desktopCustomApprovalRequest = 'v2_' + 'r'.repeat(43);
const desktopCustomDenialRequest = 's'.repeat(43);
const desktopCustomUri = 'teyvatguide://oauth/hutao/callback';
const desktopPage = '/desktop-authorize/?request=' + desktopRequest;
const desktopApprovalPage = '/desktop-authorize/?request=' + desktopApprovalRequest;
const desktopConsent = '/api/web/desktop-authorization/';
const desktopClientId = '716acc5a-b183-4dcb-a48e-105322193ce7';
const firstOwnerRevision = '6b6ea649-979f-42a6-ad82-431e71ec7b3e';
const metadataHost = 'https://hutao-metadata-pages.snapgenshin.cn';
const untrustedBanner = 'https://untrusted-wish-assets.example/banner.png';
const wishRecord = (id, item, type, time) => ({
  Id: String(9007199254740993n + BigInt(id)), ItemId: item, GachaType: type, QueryType: type === 400 ? 301 : type, Time: time,
});
const archive = [
  wishRecord(0, 11301, 301, '2025-01-01T00:59:58Z'),
  wishRecord(1, 10000003, 301, '2025-01-01T00:59:59Z'),
  wishRecord(2, 10000002, 400, '2025-01-01T01:00:00Z'),
  ...Array.from({ length: 26 }, (_, i) => wishRecord(i + 3, 11301, 301, '2025-01-01T01:00:00Z')),
  wishRecord(29, 11301, 500, '2025-01-01T02:00:00Z'),
].reverse();
const sequenceOnly = process.argv.includes('--wish-sequence');
const desktopOnly = process.argv.includes('--desktop-auth');
const developerOnly = process.argv.includes('--developer-platform');

function sequenceArchive() {
  let id = 0;
  return [
    [301, [16, 44, 28, 76, 42, 33, 84, 53, 56, 1, 65, 72, 95, 62]],
    [302, [27, 35, 54, 68, 45]],
    [200, [54, 83, 47, 68, 77]],
  ].flatMap(([type, lengths]) => lengths.flatMap((length, fragmentIndex) =>
    Array.from({ length }, (_, index) => {
      const terminal = index === length - 1;
      const item = terminal ? (fragmentIndex % 2 === 0 ? 10000003 : 10000002)
        : length === 95 && index === 17 ? 99999999
          : index % 20 === 4 ? 11401 : index % 20 === 14 ? 11403 : 11301;
      return wishRecord(id++, item, terminal && type === 301 && fragmentIndex % 2 ? 400 : type, '2025-01-01T01:00:00Z');
    }))).reverse();
}
const paths = {
  '/index.html': 'account/developer-license/', '/redeem.html': 'account/redeem/',
  '/gacha-export.html': 'account/gacha-export/', '/admin/user-agent.html': 'account/maintenance/user-agent/',
};

function json(response, status, payload, headers = {}) {
  response.writeHead(status, { 'Content-Type': 'application/json', ...headers });
  response.end(payload === undefined ? undefined : JSON.stringify(payload));
}

async function readBody(request) {
  const chunks = [];
  for await (const chunk of request) chunks.push(chunk);
  return JSON.parse(Buffer.concat(chunks).toString());
}

async function mockWishMetadata(page) {
  const fixture = { reads: [], version: 'alpha', eventVersion: 'initial', offline: false, untrustedRequests: 0 };
  await page.route(metadataHost + '/**', async (route) => {
    const [, , lang, ...parts] = new URL(route.request().url()).pathname.split('/');
    const file = parts.join('/');
    fixture.reads.push(lang + '/' + file);
    assert.equal((await route.request().allHeaders()).cookie, undefined);
    if (fixture.offline) return route.abort();
    const chinese = lang === 'CHS';
    const end = '2025-01-02T00:00:00+08:00';
    const events = [
      { Name: 'Previous banner', Type: 301, From: '2025-01-01T00:00:00+08:00', To: '2025-01-01T08:59:59+08:00', UpOrangeList: [10000002] },
      { Name: 'Next banner', Type: 301, From: '2025-01-01T09:00:00+08:00', To: end, UpOrangeList: [10000003] },
      { Name: 'Parallel banner', Type: 400, From: '2024-12-31T18:00:00-07:00', To: end, UpOrangeList: [10000002] },
    ];
    if (fixture.eventVersion === 'updated') {
      events.push({ Name: 'Newly matched banner', Type: 500, From: '2025-01-01T10:00:00+08:00', To: end, UpOrangeList: [], Banner: untrustedBanner });
    }
    const value = {
      'Meta.json': { GachaEvent: fixture.eventVersion, Weapon: 'initial', 'Avatar/10000002': fixture.version, 'Avatar/10000003': 'initial' },
      'GachaEvent.json': events.map((event) => ({ Version: '5.3', Banner: 'https://sdk.hoyoverse.com/banner.png', UpPurpleList: [], ...event })),
      'Weapon.json': [
        { Id: 11301, Name: chinese ? '测试武器' : 'Bronze Sword', Icon: 'UI_EquipIcon_Test', RankLevel: 3 },
        { Id: 11401, Name: chinese ? '西风剑' : 'Favonius Sword', Icon: 'UI_EquipIcon_Sword_Zephyrus', RankLevel: 4 },
        { Id: 11403, Name: chinese ? '祭礼剑' : 'Sacrificial Sword', Icon: 'UI_EquipIcon_Sword_Fossil', RankLevel: 4 },
      ],
      'Avatar/10000002.json': { Id: 10000002, Name: chinese ? '测试角色' : fixture.version === 'alpha' ? 'Featured Avatar' : 'Updated Avatar', Icon: 'UI_AvatarIcon_Test', Quality: 5 },
      'Avatar/10000003.json': { Id: 10000003, Name: 'Off-banner Avatar', Icon: 'UI_AvatarIcon_TestOther', Quality: 5 },
    }[file];
    await route.fulfill({ status: value ? 200 : 404, json: value ?? {}, headers: { 'Access-Control-Allow-Origin': '*' } });
  });
  await page.route('https://sdk.hoyoverse.com/banner.png', (route) => route.fulfill({ status: 404 }));
  await page.route(untrustedBanner, (route) => { fixture.untrustedRequests++; return route.abort(); });
  await page.route('https://static-tiny.snapgenshin.cn/**', (route) => route.fulfill({ status: 404 }));
  return fixture;
}

async function checkWishSequence(browser, local, errors) {
  const fixture = sequenceArchive();
  async function openArchive(options) {
    const context = await browser.newContext(options);
    await context.addCookies([{ name: 'fixture', value: 'user', url: local }]);
    const page = await context.newPage();
    page.on('pageerror', (error) => errors.push(error.message));
    await mockWishMetadata(page);
    await page.route('**/api/web/account/gacha-export', (route) => route.fulfill({ json: [{ Uid: '100000002', ItemCount: fixture.length }] }));
    await page.route('**/api/web/account/gacha-records/100000002**', async (route) => {
      const cursor = new URL(route.request().url()).searchParams.get('beforeId');
      const offset = cursor ? fixture.findIndex(({ Id }) => Id === cursor) + 1 : 0;
      const items = fixture.slice(offset, offset + 250);
      await route.fulfill({ json: { Items: items, NextBeforeId: offset + items.length < fixture.length ? items.at(-1).Id : null } });
    });
    await page.goto(local + '/account/gacha-export/');
    return page;
  }

  const page = await openArchive({ locale: 'en-US', viewport: { width: 1440, height: 930 }, reducedMotion: 'reduce' });
  const weaponIcon = /^https:\/\/static-tiny\.snapgenshin\.cn\/EquipIcon\/UI_EquipIcon_Sword_(Zephyrus|Fossil)\.png$/;
  await page.route(weaponIcon, (route) => route.fulfill({
    contentType: 'image/png',
    body: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aE1sAAAAASUVORK5CYII=', 'base64'),
  }));
  const pool = page.locator('.wish-pool').filter({ has: page.getByRole('heading', { name: 'Character Event Wish', exact: true }) });
  const list = pool.getByRole('button', { name: 'List view', exact: true });
  const sequence = pool.getByRole('button', { name: 'Wish spectrum', exact: true });
  const view = pool.getByRole('region', { name: 'Wish spectrum' });
  const first = view.locator('.wish-sequence-row:not([data-empty])').first();
  const track = first.getByRole('group', { name: /Browse sequence/ });
  const plot = track.locator('svg');
  const point = (box, index, scale = 95) => ({ x: 9 + (box.width - 18) * index / (scale - 1), y: 10 });
  const ratio = pool.getByRole('button', { name: 'Rarity ratio' });
  const grid = pool.getByRole('button', { name: 'Grid view' });
  assert.equal(await sequence.getAttribute('aria-pressed'), 'true');
  await ratio.click();
  await plot.waitFor();
  assert.equal(await view.getByText(/The archive may have gaps/).count(), 0);
  assert.equal(await view.getByRole('list', { name: 'Wishes by rarity' }).count(), 0);
  assert.equal(await ratio.getAttribute('aria-pressed'), 'true');
  assert.equal(await view.locator('.wish-sequence-row:not([data-empty])').count(), 12);
  assert.equal(await view.locator('[data-luck]').count(), 0);
  const emptyTrack = view.locator('.wish-sequence-row[data-empty] svg');
  assert.equal(await emptyTrack.locator('line').count(), 1);
  assert.equal(await emptyTrack.locator('[data-rarity]').count(), 0);
  assert.equal(await emptyTrack.locator('.wish-spectrum-halo').count(), 0);
  assert.equal(await page.getByRole('region', { name: 'Wish spectrum' }).count(), 3);
  assert.equal(await pool.locator('.wish-pool-layout button[aria-pressed]').count(), 3);
  assert.equal(await list.getAttribute('aria-pressed'), 'false');
  const viewBox = await plot.getAttribute('viewBox');
  assert.match(viewBox, /^0 0 [\d.]+ 20$/);
  await first.locator('.wish-sequence-flag').getByText('Featured', { exact: true }).waitFor();
  const readTrackColors = () => track.locator('svg [data-rarity]').evaluateAll((marks) =>
    Object.fromEntries(marks.map((mark) => [mark.dataset.rarity, getComputedStyle(mark).fill])));
  const trackColors = { 3: 'rgb(214, 217, 224)', 4: 'rgb(154, 123, 198)', 5: 'rgb(212, 163, 72)' };
  assert.deepEqual(await readTrackColors(), trackColors);
  assert.equal(await plot.locator('[data-rarity]').count(), 62);
  const backgroundTrack = plot.locator('.wish-spectrum-baseline');
  const recordedTrack = plot.locator('.wish-spectrum-recorded');
  assert.ok(Number(await recordedTrack.getAttribute('x2')) < Number(await backgroundTrack.getAttribute('x2')));
  assert.ok(await plot.locator('circle[data-rarity="3"]').count() > 0);
  assert.ok(await plot.locator('rect[data-rarity="4"]').count() > 0);
  assert.equal(await plot.locator('rect[data-rarity="4"]').first().getAttribute('height'), '9');
  assert.deepEqual(await first.locator('.wish-sequence-identity strong, .wish-sequence-flag, .wish-sequence-count-number, .wish-sequence-count-unit')
    .evaluateAll((elements) => elements.map((element) => getComputedStyle(element).fontWeight)), ['500', '400', '600', '400']);
  const countTypography = await first.locator('.wish-sequence-count').evaluate((element) => {
    const [number, unit] = Array.from(element.children, (child) => getComputedStyle(child));
    const muted = getComputedStyle(element.closest('.wish-sequence').querySelector('.wish-sequence-axis')).color;
    return {
      gap: getComputedStyle(element).columnGap,
      ratio: Number.parseFloat(unit.fontSize) / Number.parseFloat(number.fontSize),
      usesMutedColor: unit.color === muted && unit.color !== number.color,
    };
  });
  assert.equal(countTypography.gap, '4px');
  assert.ok(Math.abs(countTypography.ratio - .72) < .005 && countTypography.usesMutedColor);
  assert.equal(await plot.locator('path[data-rarity="5"]').count(), 1);
  assert.equal(await plot.locator('pattern').count(), 0);
  const box = await plot.boundingBox();
  await track.click({ position: point(box, 70) });
  assert.equal(await page.getByRole('dialog').count(), 0);
  await track.hover({ position: point(box, 4) });
  const tooltip = page.locator('.wish-sequence-tooltip');
  await tooltip.getByText('Favonius Sword', { exact: true }).waitFor();
  await tooltip.getByText('Saved wish 5 · 4-star', { exact: true }).waitFor();
  assert.equal(await tooltip.locator('time').getAttribute('datetime'), '2025-01-01T01:00:00Z');
  assert.match(await tooltip.locator('time').textContent(), /UTC$/);
  assert.match(await tooltip.locator('img').getAttribute('src'), /Sword_Zephyrus\.png$/);
  assert.ok(await tooltip.locator('img').evaluate(async (image) => { await image.decode(); return image.naturalWidth; }));
  await track.hover({ position: point(box, 14) });
  await tooltip.getByText('Sacrificial Sword', { exact: true }).waitFor();
  assert.match(await tooltip.locator('img').getAttribute('src'), /Sword_Fossil\.png$/);
  assert.ok(await tooltip.locator('img').evaluate(async (image) => { await image.decode(); return image.naturalWidth; }));
  for (const index of [15, 61, 70]) {
    await track.hover({ position: point(box, index) });
    await tooltip.waitFor({ state: 'hidden' });
  }
  const longRow = view.locator('.wish-sequence-row').filter({ hasText: '95 pulls' });
  const unknown = longRow.locator('circle[data-rarity="0"]');
  assert.ok(await unknown.isVisible());
  await unknown.hover();
  await tooltip.waitFor({ state: 'hidden' });
  const shortStar = view.locator('.wish-sequence-row').filter({ has: page.getByText('1 pull', { exact: true }) }).locator('path[data-rarity="5"]');
  const adjacentStar = view.locator('.wish-sequence-row').filter({ has: page.getByText('56 pulls', { exact: true }) }).locator('path[data-rarity="5"]');
  for (const star of [shortStar, adjacentStar, longRow.locator('path[data-rarity="5"]')]) {
    const geometry = await star.evaluate((element) => {
      const mark = element.getBoundingClientRect();
      const bounds = element.ownerSVGElement.getBoundingClientRect();
      return { fullSize: Math.abs(mark.width - 12) < .2 && Math.abs(mark.height - 12) < .2, inside: mark.left >= bounds.left && mark.right <= bounds.right };
    });
    assert.deepEqual(geometry, { fullSize: true, inside: true });
  }
  await track.click({ position: point(box, 14) });
  await first.locator('.wish-sequence-item').click();
  assert.equal(await page.getByRole('dialog').count(), 0);
  await track.focus();
  await track.press('End');
  await tooltip.getByText('Saved wish 62 · 5-star').waitFor();
  await track.press('Enter');
  assert.equal(await page.getByRole('dialog').count(), 0);
  await page.keyboard.press('Escape');
  await tooltip.waitFor({ state: 'hidden' });
  assert.equal(await track.evaluate((element) => element === document.activeElement), true);

  const axis = view.locator('.wish-sequence-axis');
  const boxAxis = await axis.boundingBox();
  assert.ok(Math.abs(boxAxis.width - box.width) < 1);
  await view.getByRole('button', { name: 'Next page', exact: true }).click();
  await view.getByText('Unknown starting point').waitFor();
  assert.equal(await view.locator('.wish-sequence-row').count(), 2);
  assert.equal(await view.locator('.wish-sequence-track svg').first().getAttribute('viewBox'), viewBox);
  await pool.getByRole('button', { name: 'Collapse banner' }).click();
  assert.equal(await view.count(), 0);
  await pool.getByRole('button', { name: 'Expand banner' }).click();
  await view.waitFor();
  assert.equal(await ratio.getAttribute('aria-pressed'), 'true');
  await list.click();
  const classic = pool.locator('.wish-pool-items.is-list li').first();
  await classic.getByText('Featured Avatar', { exact: true }).waitFor();
  assert.match(await classic.evaluate((row) => getComputedStyle(row, '::before').backgroundImage), /linear-gradient/);
  assert.ok(await classic.evaluate((row) => Number.parseFloat(getComputedStyle(row, '::before').width) > 0));
  assert.equal(await view.count(), 0);
  assert.equal(await page.getByRole('region', { name: 'Wish spectrum' }).count(), 2);
  await page.reload();
  assert.equal(await list.getAttribute('aria-pressed'), 'true');
  await classic.waitFor();
  await grid.click();
  await pool.locator('.wish-pool-items:not(.is-list) li').first().waitFor();
  assert.equal(await view.count(), 0);
  const switchTimes = await pool.evaluate(async (element) => {
    const [, grid, sequence] = element.querySelectorAll('.wish-pool-layout button[aria-pressed]');
    const waitFrame = () => new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    const samples = [];
    for (let i = 0; i < 16; i += 1) {
      grid.click();
      await waitFrame();
      const start = performance.now();
      sequence.click();
      await waitFrame();
      if (i > 0) samples.push(performance.now() - start);
    }
    return samples.sort((a, b) => a - b);
  });
  console.log(`${fixture.length} records, cached Chromium switch p95 ${switchTimes[Math.ceil(switchTimes.length * .95) - 1].toFixed(2)} ms (15 runs, including two frames)`);
  await page.reload();
  await view.getByText('95 pulls', { exact: true }).waitFor();
  assert.equal(await sequence.getAttribute('aria-pressed'), 'true');
  const frameDesktop = () => view.evaluate((element) => { element.scrollIntoView(); window.scrollBy(0, -365); });
  await frameDesktop();
  await page.screenshot({ path: path.join(artifacts, 'portal-wish-sequence-desktop.png'), animations: 'disabled' });
  await page.getByRole('button', { name: 'Toggle color theme', exact: true }).click();
  assert.deepEqual(await readTrackColors(), trackColors);
  await frameDesktop();
  await page.screenshot({ path: path.join(artifacts, 'portal-wish-sequence-desktop-dark.png'), animations: 'disabled' });
  await page.emulateMedia({ forcedColors: 'active' });
  await page.evaluate(() => { document.documentElement.style.zoom = '2'; });
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
  await page.context().close();

  const mobile = await openArchive({ locale: 'zh-TW', viewport: { width: 320, height: 820 }, isMobile: true, hasTouch: true, deviceScaleFactor: 1, colorScheme: 'dark', reducedMotion: 'reduce' });
  const mobilePool = mobile.locator('.wish-pool').first();
  assert.equal(await mobilePool.getByRole('button', { name: '祈愿星谱', exact: true }).getAttribute('aria-pressed'), 'true');
  await mobilePool.getByText('1 条星级未知').waitFor();
  const viewport = mobilePool.locator('.wish-sequence-scroll');
  assert.equal(await mobile.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
  assert.equal(await viewport.evaluate((element) => element.scrollWidth > element.clientWidth), true);
  const mobileRow = mobilePool.locator('.wish-sequence-row').filter({ hasText: '95 抽' });
  const rowLabel = mobileRow.locator('.wish-sequence-item');
  const before = await rowLabel.boundingBox();
  await viewport.evaluate((element) => { element.scrollLeft = element.scrollWidth; });
  const after = await rowLabel.boundingBox();
  assert.ok(Math.abs(before.x - after.x) < 1);
  await viewport.evaluate((element) => { element.scrollLeft = 0; });
  await mobilePool.locator('.wish-sequence').evaluate((element) => { element.scrollIntoView(); window.scrollBy(0, -70); });
  await mobile.screenshot({ path: path.join(artifacts, 'portal-wish-sequence-mobile-dark.png'), animations: 'disabled' });
  await rowLabel.tap();
  const mobileTrack = mobileRow.locator('.wish-sequence-track');
  await mobileTrack.tap({ position: point(await mobileTrack.boundingBox(), 4) });
  assert.equal(await mobile.getByRole('dialog').count(), 0);
  await mobile.locator('.wish-sequence-tooltip').getByText('西风剑', { exact: true }).waitFor();
  await rowLabel.tap();
  await mobile.locator('.wish-sequence-tooltip').waitFor({ state: 'hidden' });
  await mobile.setViewportSize({ width: 375, height: 820 });
  await mobile.getByRole('button', { name: '切换明暗主题', exact: true }).tap();
  await mobilePool.locator('.wish-sequence').evaluate((element) => { element.scrollIntoView(); window.scrollBy(0, -145); });
  await mobile.screenshot({ path: path.join(artifacts, 'portal-wish-sequence-mobile.png'), animations: 'disabled' });
  assert.equal(await mobile.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
  await mobile.context().close();
  console.log('Wish sequence Playwright checks passed.');
}

async function checkWishLuckPreview(browser, local, errors) {
  const page = await browser.newPage({ locale: 'zh-CN', viewport: { width: 1440, height: 1024 }, colorScheme: 'light', reducedMotion: 'reduce' });
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto(local + '/wish-preview/');
  const spectrum = page.getByRole('region', { name: '祈愿星谱', exact: true }).first();
  await spectrum.locator('.wish-spectrum-halo').first().waitFor();
  const row = (count) => spectrum.locator('.wish-sequence-row').filter({ has: page.getByText(`${count} 抽`, { exact: true }) }).first();
  assert.equal(await row(40).getAttribute('data-luck'), null);
  assert.equal(await row(40).locator('.wish-spectrum-halo').count(), 0);
  await row(95).getByText('1 条星级未知', { exact: true }).waitFor();
  assert.equal(await page.getByRole('region', { name: '祈愿星谱', exact: true }).nth(1).locator('[data-luck]').count(), 0);

  const readColors = (target) => target.evaluate((element) => {
    const context = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
    const rgb = (color) => {
      context.fillStyle = color;
      context.fillRect(0, 0, 1, 1);
      return Array.from(context.getImageData(0, 0, 1, 1).data).slice(0, 3);
    };
    const color = (selector, property) => rgb(getComputedStyle(element.querySelector(selector))[property]);
    const brightness = (rgb) => rgb.reduce((total, value, index) => {
      const channel = value / 255;
      const linear = channel <= .04045 ? channel / 12.92 : ((channel + .055) / 1.055) ** 2.4;
      return total + linear * [.2126, .7152, .0722][index];
    }, 0);
    const ink = color('.wish-sequence-count-number', 'color');
    const background = rgb(getComputedStyle(element.closest('.wish-pool')).backgroundColor);
    const luminances = [brightness(ink), brightness(background)];
    return {
      ink,
      unit: color('.wish-sequence-count-unit', 'color'),
      star: color('path[data-rarity="5"]', 'fill'),
      halo: color('.wish-spectrum-halo circle', 'fill'),
      contrast: (Math.max(...luminances) + .05) / (Math.min(...luminances) + .05),
    };
  });
  async function checkTheme() {
    const colors = await Promise.all([1, 29, 58, 74, 95].map((count) => readColors(row(count))));
    assert.deepEqual(colors[0].halo, [56, 154, 121]);
    assert.deepEqual(colors.at(-1).halo, [189, 101, 100]);
    assert.equal(new Set(colors.map(({ halo }) => halo.join())).size, 5);
    for (const { star, unit, contrast } of colors) {
      assert.deepEqual(star, [212, 163, 72]);
      assert.deepEqual(unit, colors[0].unit);
      assert.ok(contrast >= 4.5, `Lucky count contrast ${contrast.toFixed(2)}:1`);
    }
    return colors[0].ink;
  }
  const lightInk = await checkTheme();
  const frame = () => spectrum.evaluate((element) => { element.scrollIntoView(); window.scrollBy(0, -130); });
  await frame();
  await page.screenshot({ path: path.join(artifacts, 'wish-spectrum-luck-light.png'), animations: 'disabled' });
  await page.emulateMedia({ colorScheme: 'dark' });
  await page.reload();
  await spectrum.locator('.wish-spectrum-halo').first().waitFor();
  assert.notDeepEqual(await checkTheme(), lightInk);
  await frame();
  await page.screenshot({ path: path.join(artifacts, 'wish-spectrum-luck-dark.png'), animations: 'disabled' });
  await page.setViewportSize({ width: 375, height: 820 });
  await frame();
  await page.screenshot({ path: path.join(artifacts, 'wish-spectrum-luck-mobile.png'), animations: 'disabled' });
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
  await page.context().close();
  console.log('Wish luck preview checks passed.');
}

async function checkWishHistory(page, local, fixture) {
  const { reads } = fixture;
  const wishUrl = local + '/account/gacha-export/';
  const pool = page.locator('.wish-pool').filter({ has: page.getByRole('heading', { name: 'Character Event Wish', exact: true }) });
  const avatar = (name) => page.getByRole('tabpanel').getByText(name, { exact: true });
  const openFive = () => pool.getByRole('button', { name: 'List view', exact: true }).click();
  const selectTab = (name) => page.getByRole('tab', { name, exact: true }).click();
  const selectOption = async (name, option) => {
    await page.getByRole('combobox', { name, exact: true }).click();
    await page.getByRole('option', { name: option, exact: typeof option === 'string' }).click();
  };
  const changeCachedMetadata = (key, banner) => page.evaluate(async ({ key, banner }) => {
    const database = await new Promise((resolve, reject) => {
      const request = indexedDB.open('hutao-wish-metadata', 1);
      request.onsuccess = () => resolve(request.result);
      request.onerror = () => reject(request.error);
    });
    await new Promise((resolve, reject) => {
      const transaction = database.transaction('metadata', 'readwrite');
      transaction.oncomplete = resolve;
      transaction.onerror = reject;
      const store = transaction.objectStore('metadata');
      const read = store.get(key);
      read.onsuccess = () => {
        const entry = read.result;
        const updated = banner
          ? { ...entry, data: entry.data.map((event) => event.type === 500 ? { ...event, banner } : event) }
          : { ...entry, checkedAt: 0 };
        store.put(updated, key);
      };
    });
    database.close();
  }, { key, banner });
  const expiry = () => changeCachedMetadata('EN/Meta');

  await page.keyboard.press('Escape');
  await page.getByRole('link', { name: 'Overview', exact: true }).click();
  await page.waitForURL('**/account/');
  await page.getByRole('navigation', { name: 'Account navigation' }).getByRole('link', { name: 'Wish history', exact: true }).click();
  await page.waitForURL(wishUrl);
  await pool.locator('.wish-pity-bar[data-rarity="5"]').getByText('26', { exact: true }).waitFor();
  assert.match(await pool.innerText(), /Average wishes per 5-star\s+1\.5/);
  await openFive();
  await avatar('Featured Avatar').waitFor();
  await pool.getByText('Guaranteed', { exact: true }).waitFor();
  assert.deepEqual(await pool.locator('.wish-pool-item-name').allTextContents(), ['Featured Avatar', 'Off-banner Avatar']);
  await selectTab('Past banners');
  await selectOption('Past banner', '5.3 · Parallel banner');
  await page.getByRole('heading', { name: 'Parallel banner' }).waitFor();
  await selectTab('Characters');
  await avatar('Featured Avatar').waitFor();
  await selectTab('Weapons');
  await avatar('Bronze Sword').waitFor();
  await selectTab('Wish details');
  await page.getByRole('button', { name: 'Next page' }).click();
  await page.getByText('Page 2 of 2').waitFor();
  await selectOption('Banner type', 'Character event 2');
  await selectOption('Rarity', '5-star');
  assert.deepEqual(await page.locator('.wish-records strong').allTextContents(), ['Featured Avatar']);
  await selectOption('Genshin UID', /100000003/);
  await page.getByText(/Some item or banner data is missing/).waitFor();
  await selectTab('Wish details');
  await avatar('Item #99999999').waitFor();
  await selectOption('Genshin UID', /100000002/);
  await pool.locator('.wish-pity-bar[data-rarity="5"]').getByText('26', { exact: true }).waitFor();
  await page.screenshot({ path: path.join(artifacts, 'portal-wish-history-en-desktop.png'), fullPage: true });

  assert.deepEqual(reads.slice().sort(), ['EN/Avatar/10000002.json', 'EN/Avatar/10000003.json', 'EN/GachaEvent.json', 'EN/Meta.json', 'EN/Weapon.json']);
  reads.length = 0;
  await page.reload();
  await openFive();
  await avatar('Featured Avatar').waitFor();
  assert.deepEqual(reads, []);

  fixture.version = 'beta';
  await expiry();
  await page.reload();
  await openFive();
  await avatar('Updated Avatar').waitFor();
  assert.deepEqual(reads, ['EN/Meta.json', 'EN/Avatar/10000002.json']);

  reads.length = 0;
  fixture.offline = true;
  await expiry();
  await page.reload();
  await openFive();
  await avatar('Updated Avatar').waitFor();
  assert.deepEqual(reads, ['EN/Meta.json']);
  fixture.offline = false;

  await selectTab('Past banners');
  const banners = page.getByRole('combobox', { name: 'Past banner', exact: true });
  await selectOption('Past banner', '5.3 · Parallel banner');
  const selectedBanner = await banners.textContent();
  fixture.eventVersion = 'updated';
  await page.clock.fastForward('06:01:00');
  await banners.click();
  await page.getByRole('option', { name: '5.3 · Newly matched banner' }).waitFor();
  await page.keyboard.press('Escape');
  assert.equal(await banners.textContent(), selectedBanner);
  await page.getByRole('heading', { name: 'Parallel banner' }).waitFor();
  await selectOption('Past banner', '5.3 · Newly matched banner');
  await page.getByRole('heading', { name: 'Newly matched banner' }).waitFor();
  assert.equal(await page.locator('.wish-banner').count(), 0);
  assert.equal(fixture.untrustedRequests, 0);

  await changeCachedMetadata('EN/GachaEvent', untrustedBanner);
  await page.reload();
  await selectTab('Past banners');
  await page.getByRole('heading', { name: 'Newly matched banner' }).waitFor();
  assert.equal(await page.locator('.wish-banner').count(), 0);
  assert.equal(fixture.untrustedRequests, 0);

  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByRole('button', { name: 'Switch language to 简体中文' }).click();
  await page.getByRole('heading', { name: '祈愿记录', exact: true }).waitFor();
  await selectTab('角色');
  await avatar('测试角色').waitFor();
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
  await page.screenshot({ path: path.join(artifacts, 'portal-wish-history-zh-mobile.png'), fullPage: true });
  await page.getByRole('button', { name: '切换到英语' }).click();
  await page.getByRole('heading', { name: 'Wish history', exact: true }).waitFor();
  await page.setViewportSize({ width: 1440, height: 930 });
}

async function checkTabTitle(page, foreground, background) {
  await page.waitForFunction((title) => document.title === title, foreground);
  // Headless Playwright keeps every tab visible, even after bringToFront().
  await page.evaluate(() => {
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' });
    document.dispatchEvent(new Event('visibilitychange'));
  });
  try {
    assert.equal(await page.title(), background);
    assert.equal(await page.locator('.brand').innerText(), '绮良良云');
    await page.evaluate(() => { document.title = 'Navigation'; });
    assert.equal(await page.title(), background);
  } finally {
    await page.evaluate(() => {
      delete document.visibilityState;
      document.dispatchEvent(new Event('visibilitychange'));
    });
  }
  assert.equal(await page.title(), foreground);
}

async function checkAccountLayout(browser, local) {
  const page = await browser.newPage({ locale: 'en-US', viewport: { width: 1280, height: 360 } });
  try {
    await page.context().addCookies([{ name: 'fixture', value: 'admin', url: local }]);
    await page.goto(local + '/account/');
    await page.getByRole('heading', { name: 'Overview', exact: true }).waitFor();

    await checkTabTitle(page, 'Overview · 绮良良云', 'Overview · Hutao Cloud');
    const logo = page.getByRole('link', { name: '绮良良云', exact: true });
    const mark = logo.locator('img');
    assert.equal(await mark.getAttribute('src'), '/kirara-cloud.png');
    await mark.evaluate((image) => image.decode());
    assert.equal(await page.locator('link[rel="icon"]').getAttribute('href'), '/favicon.ico?v=kirara');
    assert.equal(await page.locator('link[rel="apple-touch-icon"]').getAttribute('href'), '/kirara.png');
    const sidebar = page.locator('.account-sidebar');
    const user = sidebar.locator('.account-nav-user');
    const workspace = page.locator('.account-workspace');
    const footer = workspace.locator('.site-footer');
    const initial = await Promise.all([logo.boundingBox(), sidebar.boundingBox(), user.boundingBox()]);
    const footerPosition = await footer.boundingBox();
    assert.equal(initial[2].y + initial[2].height, 360);
    assert.equal(initial[2].y, footerPosition.y);
    assert.equal(initial[2].height, footerPosition.height);
    const scrollToEnd = (element) => {
      element.scrollTop = element.scrollHeight;
      return element.scrollTop;
    };
    assert.ok(await workspace.locator('.account-workspace-content').evaluate(scrollToEnd) > 0);
    assert.ok(await sidebar.locator('.account-nav-links').evaluate(scrollToEnd) > 0);
    assert.deepEqual(await Promise.all([logo.boundingBox(), sidebar.boundingBox(), user.boundingBox()]), initial);
    assert.deepEqual(await footer.boundingBox(), footerPosition);
    assert.equal(await page.evaluate(() => window.scrollY), 0);

    // Check both sides of the language label breakpoint with the longer English name.
    const tools = page.locator('.header-tools');
    for (const width of [320, 380, 381, 390]) {
      await page.setViewportSize({ width, height: 680 });
      const [image, label, actions] = await Promise.all([mark.boundingBox(), logo.locator('span').boundingBox(), tools.boundingBox()]);
      assert.equal(image.width, image.height);
      assert.ok(image.x >= 12 && image.y >= 8);
      assert.ok(label.x - image.x - image.width >= 8);
      assert.ok(actions.x - label.x - label.width >= 8);
      assert.ok(Math.abs(image.x - (width - actions.x - actions.width)) < 1);
    }
    const menu = page.getByRole('button', { name: 'Account navigation', exact: true });
    await menu.click();
    const drawer = page.getByRole('dialog', { name: 'Your account' });
    await drawer.waitFor();
    const drawerUser = await drawer.locator('.account-nav-user').boundingBox();
    assert.equal(drawerUser.y + drawerUser.height, 680);
    await page.keyboard.press('Escape');
    await drawer.waitFor({ state: 'hidden' });
    await menu.and(page.locator(':focus')).waitFor();

    let discordLinked = false;
    let githubLinked = false;
    let hasPassword = true;
    let unlinks = 0;
    const bindingId = '9007199254740993';
    const authorization = 'https://github.com/login/oauth/authorize?fixture=profile';
    await page.route(local + account + '/profile', (route) => route.fulfill({
      json: { email: 'fixture@example.com', emailVerified: true, hasPassword, githubLinked,
        discordLinked, discordAccount: discordLinked ? { bindingId: '123', username: 'discord-fixture' } : undefined,
        githubAccount: githubLinked ? { bindingId, username: 'fixture-user' } : undefined },
    }));
    await page.route(local + auth + '/discord/bind', (route) => {
      assert.equal(route.request().headers()['x-hutao-csrf'], 'fixture-csrf');
      discordLinked = true;
      return route.fulfill({ json: { url: local + '/account/profile/?discord=linked' } });
    });
    await page.route(local + account + '/profile/discord/123', (route) => {
      assert.equal(route.request().method(), 'DELETE');
      assert.equal(route.request().headers()['x-hutao-csrf'], 'fixture-csrf');
      discordLinked = false;
      return route.fulfill({ json: { email: 'fixture@example.com', emailVerified: true, hasPassword, githubLinked, discordLinked } });
    });
    await page.route(local + account + '/profile/github/' + bindingId, (route) => {
      assert.equal(route.request().method(), 'DELETE');
      assert.equal(route.request().headers()['x-hutao-csrf'], 'fixture-csrf');
      unlinks++;
      githubLinked = false;
      return route.fulfill({ json: { email: 'fixture@example.com', emailVerified: true, hasPassword, githubLinked } });
    });
    await page.route(local + auth + '/github/bind', (route) => {
      assert.equal(route.request().method(), 'POST');
      assert.equal(route.request().headers()['x-hutao-csrf'], 'fixture-csrf');
      return route.fulfill({ json: { url: authorization } });
    });
    await page.route(authorization, (route) => {
      githubLinked = true;
      return route.fulfill({ status: 302, headers: { Location: local + '/account/profile/?github=linked' } });
    });

    await menu.click();
    await drawer.getByRole('link', { name: 'Profile', exact: true }).click();
    await page.waitForURL('**/account/profile/');
    await drawer.waitFor({ state: 'hidden' });
    assert.equal(await workspace.evaluate((element) => element.scrollTop), 0);
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 390);
    const linkGithub = page.getByRole('button', { name: 'Link GitHub', exact: true });
    await linkGithub.waitFor();
    const columns = page.locator('.profile-forms');
    const columnCount = (element) => getComputedStyle(element).gridTemplateColumns.split(' ').length;
    assert.equal(await columns.evaluate(columnCount), 1);
    await page.setViewportSize({ width: 1440, height: 930 });
    assert.equal(await columns.evaluate(columnCount), 2);
    const [emailCard, passwordCard] = await columns.locator(':scope > [data-slot="card"]').evaluateAll(
      (cards) => cards.map((card) => ({ y: card.getBoundingClientRect().y, height: card.getBoundingClientRect().height })),
    );
    assert.deepEqual(emailCard, passwordCard);
    await linkGithub.click();
    await page.getByText('GitHub account linked.', { exact: true }).waitFor();
    assert.equal(await linkGithub.count(), 0);
    const githubProfile = page.getByRole('link', { name: 'GitHub profile for fixture-user (opens in a new tab)' });
    assert.equal(await githubProfile.getAttribute('href'), 'https://github.com/fixture-user');
    assert.equal(await githubProfile.getAttribute('target'), '_blank');
    assert.equal(await githubProfile.locator('img').getAttribute('src'), '/github-mark.svg');

    const unlink = page.getByRole('button', { name: 'Unlink GitHub', exact: true });
    const confirmation = page.getByRole('alertdialog', { name: 'Unlink GitHub' });
    await unlink.click();
    await confirmation.getByRole('button', { name: 'Cancel' }).click();
    await confirmation.waitFor({ state: 'hidden' });
    assert.equal(unlinks, 0);
    await unlink.click();
    await confirmation.getByRole('button', { name: 'Unlink GitHub' }).click();
    await page.getByText('GitHub account unlinked.', { exact: true }).waitFor();
    await linkGithub.waitFor();
    assert.equal(unlinks, 1);
    await page.getByRole('button', { name: 'Link Discord', exact: true }).click();
    await page.getByText('@discord-fixture').waitFor();
    await page.getByRole('button', { name: 'Unlink Discord', exact: true }).click();
    await page.getByRole('alertdialog').getByRole('button', { name: 'Unlink Discord' }).click();
    await page.getByText('Discord account unlinked.', { exact: true }).waitFor();
    assert.equal(discordLinked, false);
    discordLinked = true;

    githubLinked = true;
    hasPassword = false;
    await page.reload();
    await githubProfile.waitFor();
    assert.equal(await unlink.isDisabled(), true);
    assert.equal(await page.getByRole('button', { name: 'Unlink Discord', exact: true }).isDisabled(), true);
    await page.getByText('Set a Passport password before unlinking GitHub.', { exact: true }).waitFor();
    console.log('Account layout passed on desktop and mobile.');
    console.log('Profile card heights, GitHub profile links, binding and protected unlink passed.');
  } finally {
    await page.close();
  }
}

async function checkDesktopAuthorization(browser, local, localCallback, callbacks, errors) {
  const administrator = await browser.newPage({ locale: 'en-US' });
  const user = await browser.newPage({ locale: 'en-US' });
  for (const page of [administrator, user]) page.on('pageerror', (failure) => errors.push(failure.message));

  try {
    await administrator.context().addCookies([{ name: 'fixture', value: 'admin', url: local }]);
    await administrator.goto(local + '/account/maintenance/desktop-applications/');
    await administrator.getByLabel('Application name').fill('Wish Fixture');
    await administrator.getByLabel('Publisher').fill('Test Publisher');
    await administrator.getByLabel('Project website').fill('https://example.com/wish');
    await administrator.getByLabel('Callback URL').fill('http://127.0.0.1/hutao/callback');
    const profilePermission = administrator.getByLabel(/linked GitHub username/);
    assert.equal(await profilePermission.isChecked(), false);
    await profilePermission.check();
    await administrator.getByLabel('Read cloud wish records', { exact: true }).check();
    await administrator.getByLabel('Upload wish records', { exact: true }).check();
    const deletePermission = administrator.getByLabel(/Permanently delete a UID/);
    assert.equal(await deletePermission.isChecked(), false);
    await deletePermission.check();
    await administrator.getByRole('button', { name: 'Register application' }).click();
    await administrator.getByRole('status').filter({ hasText: desktopClientId }).waitFor();

    await user.goto(local + desktopPage);
    await user.waitForURL((url) => url.searchParams.get('returnTo') === desktopPage);
    await user.getByLabel('Email', { exact: true }).fill('fixture@example.com');
    await user.getByLabel('Password', { exact: true }).fill('fixture-password');
    await user.getByRole('button', { name: 'Sign in', exact: true }).click();
    await user.getByRole('heading', { name: 'Authorize Wish Fixture' }).waitFor();
    await user.getByText('Test Publisher', { exact: true }).waitFor();
    await user.getByText('Upload wish records', { exact: true }).waitFor();
    assert.equal(await user.getByText(/Permanently delete a UID/).count(), 0);
    assert.equal(await user.getByText(/linked GitHub username/).count(), 0);
    await user.getByRole('button', { name: 'Switch language to 简体中文' }).click();
    await user.getByText('当前登录账号', { exact: true }).waitFor();
    await user.getByRole('button', { name: '切换到英语' }).click();
    await user.getByRole('button', { name: 'Switch account' }).click();
    await user.waitForURL((url) => url.searchParams.get('returnTo') === desktopPage);
    await user.getByRole('button', { name: 'Continue with GitHub' }).click();
    await user.getByRole('heading', { name: 'Authorize Wish Fixture' }).waitFor();

    await user.getByRole('button', { name: 'Cancel', exact: true }).click();
    await user.waitForURL(localCallback + '?error=access_denied&state=fixture-state');
    await user.goto(local + desktopPage);
    await user.getByRole('alert').getByText(/This authorization request has expired/).waitFor();
    assert.equal(await user.getByRole('button', { name: 'Authorize', exact: true }).count(), 0);
    await user.goto(local + desktopApprovalPage);
    await user.getByText(/email, its verification status, and your linked GitHub username/).waitFor();
    await user.getByRole('button', { name: 'Switch language to 简体中文' }).click();
    await user.getByText(/邮箱验证状态及已绑定的 GitHub 用户名/).waitFor();
    await user.getByRole('button', { name: '切换到英语' }).click();
    await user.getByText(/Permanently delete a UID/).waitFor();
    await user.getByRole('button', { name: 'Authorize', exact: true }).click();
    await user.waitForURL(localCallback + '?code=fixture-code&state=fixture-state');
    assert.deepEqual(callbacks, [
      '/hutao/callback?error=access_denied&state=fixture-state',
      '/hutao/callback?code=fixture-code&state=fixture-state',
    ]);

    for (const [handle, decision, query] of [
      [desktopCustomApprovalRequest, 'Authorize', '?code=fixture-code&state=fixture-state'],
      [desktopCustomDenialRequest, 'Cancel', '?error=access_denied&state=fixture-state'],
    ]) {
      const consentPage = local + '/desktop-authorize/?request=' + handle;
      await user.goto(consentPage);
      await user.getByRole('button', { name: decision, exact: true }).click();
      const launch = user.getByRole('link', { name: 'Return to Wish Fixture' });
      await launch.waitFor();
      assert.equal(await launch.getAttribute('href'), desktopCustomUri + query);
      assert.equal(user.url(), consentPage);
      await user.waitForFunction(() => document.activeElement?.textContent === 'Return to Wish Fixture');
    }

    await user.goto(local + '/account/profile/');
    const authorization = user.getByRole('heading', { name: 'Authorized desktop applications' });
    await authorization.waitFor();
    const revoke = user.getByRole('button', { name: 'Revoke access', exact: true });
    await revoke.press('Enter');
    await user.getByRole('alertdialog').getByRole('button', { name: 'Cancel' }).click();
    await user.waitForFunction(() => document.activeElement?.textContent === 'Revoke access');
    await revoke.press('Enter');
    await user.getByRole('alertdialog').getByRole('button', { name: 'Revoke access' }).click();
    await user.getByText('You have no active desktop application authorizations.').waitFor();
    await user.waitForFunction(() => document.activeElement?.textContent === 'Authorized desktop applications');

    const disable = administrator.getByRole('button', { name: 'Disable', exact: true });
    await disable.press('Enter');
    await administrator.getByRole('alertdialog').getByRole('button', { name: 'Cancel' }).click();
    await administrator.waitForFunction(() => document.activeElement?.textContent === 'Disable');
    await disable.press('Enter');
    await administrator.getByRole('alertdialog').getByRole('button', { name: 'Disable', exact: true }).click();
    await administrator.getByText('Disabled', { exact: true }).waitFor();
    await administrator.waitForFunction(() => document.activeElement?.textContent === 'Registered applications');
    console.log('Desktop application registration, browser sign-in, loopback, revocation and disable passed.');
  } finally {
    await administrator.close();
    await user.close();
  }
}

async function fillLicenseApplication(page) {
  await page.getByLabel('What should we call you?').fill('Fixture Developer');
  await page.getByLabel('Your GitHub ID').fill('edited-fixture');
  await page.getByLabel('Your project URL').fill('https://example.com/open-source');
  await page.getByRole('radio', { name: 'None of the above' }).check();
  for (const confirmation of await page.getByRole('group', { name: 'Project declarations' }).getByRole('checkbox').all()) {
    await confirmation.check();
  }
}

async function checkDeveloperPlatform(browser, local, errors) {
  const maintainer = await browser.newPage({ locale: 'en-US' });
  const developer = await browser.newPage({ locale: 'en-US' });
  for (const page of [maintainer, developer]) page.on('pageerror', (failure) => errors.push(failure.message));
  try {
    await maintainer.context().addCookies([{ name: 'fixture', value: 'admin', url: local }]);
    await developer.context().addCookies([{ name: 'fixture', value: 'user', url: local }]);
    await developer.goto(local + '/account/developer-license/');
    await developer.getByRole('heading', { name: 'Developer platform' }).waitFor();
    await developer.waitForFunction(() => document.title.startsWith('Developer platform'));
    await developer.getByRole('button', { name: 'Submit application' }).waitFor();
    const github = developer.getByLabel('Your GitHub ID');
    assert.equal(await github.inputValue(), 'linked-fixture');
    await github.fill('invalid_name');
    assert.equal(await github.evaluate((input) => input.validity.patternMismatch), true);
    await developer.getByRole('button', { name: 'Submit application' }).click();
    assert.equal(await developer.locator('form').evaluate((form) => form.checkValidity()), false);

    await fillLicenseApplication(developer);
    assert.equal(await github.evaluate((input) => input.validity.valid), true);
    const confirmations = developer.getByRole('group', { name: 'Project declarations' }).getByRole('checkbox');
    await confirmations.last().uncheck();
    assert.equal(await developer.locator('form').evaluate((form) => form.checkValidity()), false);
    await confirmations.last().check();
    await developer.getByRole('button', { name: 'Submit application' }).click();
    await developer.getByText(/Your application is under review/).waitFor();
    await developer.reload();
    await developer.getByText(/Your application is under review/).waitFor();
    assert.equal(await developer.getByRole('button', { name: 'Submit application' }).count(), 0);

    await maintainer.goto(local + '/account/');
    await maintainer.getByRole('link', { name: 'Developer license reviews' }).click();
    await maintainer.getByRole('link', { name: 'edited-fixture' }).waitFor();
    await maintainer.getByRole('button', { name: 'Reject', exact: true }).click();
    await maintainer.getByRole('textbox', { name: 'Reason for rejection' }).fill('Please add attribution.');
    await maintainer.getByRole('dialog').getByRole('button', { name: 'Reject', exact: true }).click();
    await maintainer.getByText('No applications are awaiting review.').waitFor();
    await maintainer.getByRole('button', { name: 'Reviewed' }).click();
    await maintainer.getByText('Please add attribution.', { exact: true }).waitFor();
    await developer.getByRole('button', { name: 'Refresh status' }).click();
    await developer.getByText('Please add attribution.', { exact: true }).waitFor();

    await fillLicenseApplication(developer);
    await developer.getByRole('button', { name: 'Submit application' }).click();
    await developer.getByText(/Your application is under review/).waitFor();
    await maintainer.getByRole('button', { name: 'Under review' }).click();
    await maintainer.getByRole('button', { name: 'Approve', exact: true }).click();
    await maintainer.getByRole('dialog').getByRole('button', { name: 'Approve', exact: true }).click();
    await maintainer.getByText('No applications are awaiting review.').waitFor();

    await developer.getByRole('button', { name: 'Refresh status' }).click();
    await developer.getByLabel('Application name').fill('Developer Fixture');
    await developer.getByLabel('Publisher').fill('Fixture Studio');
    const project = developer.getByLabel('Project website');
    const callback = developer.getByLabel('Callback URL');
    await project.fill('https://example.com/developer');
    await callback.fill('http://localhost/callback');
    assert.equal((await project.boundingBox()).y, (await callback.boundingBox()).y);
    await developer.getByRole('button', { name: 'Submit for review' }).click();
    const callbackError = developer.locator('#desktop-callback-error').getByRole('alert');
    await callbackError.getByText(/Enter an HTTP loopback URL on 127.0.0.1/).waitFor();
    assert.equal(await callback.getAttribute('aria-invalid'), 'true');
    assert.equal((await project.boundingBox()).y, (await callback.boundingBox()).y);

    await callback.fill(desktopCustomUri);
    await callbackError.waitFor({ state: 'hidden' });
    await developer.getByRole('button', { name: 'Submit for review' }).click();
    const ownedApp = developer.getByRole('article').filter({ hasText: 'Developer Fixture' });
    await ownedApp.getByText('Under review', { exact: true }).waitFor();
    await ownedApp.getByText(desktopCustomUri, { exact: true }).waitFor();
    assert.equal(await ownedApp.locator('code').getByText(developerClientId).count(), 0);
    assert.equal(await ownedApp.getByRole('button', { name: 'Integration guide' }).count(), 0);
    assert.equal(await callback.isVisible(), true);

    await maintainer.getByRole('link', { name: 'Desktop applications' }).click();
    await maintainer.getByRole('article').filter({ hasText: 'Developer Fixture' }).getByRole('button', { name: 'Approve' }).click();
    await maintainer.getByRole('dialog').getByRole('button', { name: 'Approve', exact: true }).click();
    await maintainer.getByText(developerClientId, { exact: true }).waitFor();
    await maintainer.getByRole('button', { name: 'Reviewed', exact: true }).click();
    await maintainer.getByText('Approved', { exact: true }).waitFor();

    const refreshApps = developer.getByRole('button', { name: 'Refresh application status' });
    const guideButton = ownedApp.getByRole('button', { name: 'Integration guide' });
    const disableButton = ownedApp.getByRole('button', { name: 'Disable' });
    await refreshApps.click();
    await guideButton.waitFor();
    await callback.waitFor({ state: 'hidden' });

    await developer.reload();
    await guideButton.waitFor();
    assert.equal(await callback.isVisible(), false);
    const applicationToggle = developer.locator('summary').filter({ hasText: 'Request a new application' });
    await applicationToggle.click();
    await project.fill('https://example.com/unsent');
    await Promise.all([
      developer.waitForResponse((response) => new URL(response.url()).pathname === developerApplications && response.request().method() === 'GET'),
      refreshApps.click(),
    ]);
    assert.equal(await project.isVisible(), true);
    assert.equal(await project.inputValue(), 'https://example.com/unsent');
    await applicationToggle.click();
    await project.waitFor({ state: 'hidden' });

    assert.ok((await guideButton.boundingBox()).x < (await disableButton.boundingBox()).x);
    await guideButton.click();
    const guide = developer.getByRole('dialog', { name: 'Integration guide' });
    await guide.getByText('Desktop integration for Developer Fixture', { exact: true }).waitFor();
    const examples = await guide.locator('pre code').allTextContents();
    const authorizationExample = examples.find((example) => example.startsWith('GET ' + local + '/api/desktop-auth/authorize?'));
    assert.ok(authorizationExample);
    const authorization = new URL(authorizationExample.slice(4));
    assert.equal(authorization.origin, local);
    assert.equal(authorization.pathname, '/api/desktop-auth/authorize');
    assert.equal(authorization.searchParams.get('client_id'), developerClientId);
    assert.equal(authorization.searchParams.get('redirect_uri'), desktopCustomUri);
    assert.equal(authorization.searchParams.get('scope'), 'identity');
    assert.equal(await guide.getByText('GET /api/desktop-auth/profile', { exact: true }).count(), 0);
    assert.equal(authorization.searchParams.get('code_challenge_method'), 'S256');
    assert.ok(examples.some((example) => example.startsWith(desktopCustomUri + '?code=AUTHORIZATION_CODE&state=STATE') && example.includes(desktopCustomUri + '?error=access_denied&state=STATE')));
    const tokenExamples = examples.filter((example) => example.startsWith('POST /api/desktop-auth/token'));
    assert.equal(tokenExamples.length, 2);
    const exchange = new URLSearchParams(tokenExamples[0].split('\n\n')[1]);
    assert.equal(exchange.get('grant_type'), 'authorization_code');
    assert.equal(exchange.get('redirect_uri'), authorization.searchParams.get('redirect_uri'));
    assert.equal(exchange.get('code_verifier'), 'CODE_VERIFIER');
    const refresh = new URLSearchParams(tokenExamples[1].split('\n\n')[1]);
    assert.equal(refresh.get('grant_type'), 'refresh_token');
    assert.equal(refresh.get('client_id'), developerClientId);
    assert.equal(refresh.get('refresh_token'), 'REFRESH_TOKEN');
    for (const endpoint of [
      'GET /api/desktop-auth/me',
      'GET /api/desktop-auth/gacha/entries',
      'GET /api/desktop-auth/gacha/records/{uid}',
      'POST /api/desktop-auth/gacha/records',
    ]) {
      await guide.getByText(endpoint, { exact: true }).waitFor();
    }

    await developer.setViewportSize({ width: 390, height: 844 });
    const bounds = await guide.boundingBox();
    assert.ok(bounds.x >= 0 && bounds.x + bounds.width <= 390);
    const guideBody = guide.getByRole('region', { name: 'Integration guide' });
    assert.ok(await guideBody.evaluate((element) => element.scrollHeight > element.clientHeight
      && element.scrollWidth === element.clientWidth));
    await guideBody.press('End');
    await developer.waitForFunction(() => document.activeElement.scrollTop > 0);
    await developer.keyboard.press('Escape');
    await guide.waitFor({ state: 'hidden' });
    assert.equal(await guideButton.evaluate((button) => document.activeElement === button), true);

    await developer.setViewportSize({ width: 1280, height: 720 });
    await developer.getByRole('button', { name: 'Switch language to 简体中文' }).click();
    await ownedApp.getByRole('button', { name: '接入指南' }).click();
    const chineseGuide = developer.getByRole('dialog', { name: '接入指南' });
    await chineseGuide.getByRole('heading', { name: '刷新令牌与恢复登录' }).waitFor();
    await chineseGuide.getByRole('button', { name: '关闭接入指南' }).click();
    await chineseGuide.waitFor({ state: 'hidden' });
    await developer.getByRole('button', { name: '切换到英语' }).click();
    await ownedApp.locator('summary').filter({ hasText: 'Request additional permissions' }).click();
    await ownedApp.getByLabel(/linked GitHub username/).check();
    await ownedApp.getByLabel(/Permanently delete a UID/).check();
    const submitChange = ownedApp.getByRole('button', { name: 'Submit for review' });
    const changeUrl = local + developerApplications + '/' + developerClientId + '/scope-requests';
    const submissions = [];
    developer.on('request', (request) => {
      if (request.url() === changeUrl) submissions.push(request.postDataJSON().SubmissionId);
    });
    const failOnce = (route) => route.fulfill({ status: 503, json: { error: 'unavailable' } });
    await developer.route(changeUrl, failOnce, { times: 1 });
    await Promise.all([developer.waitForResponse((r) => r.url() === changeUrl && r.status() === 503), submitChange.click()]);
    // The POST succeeds on retry but the list refresh fails, leaving the same form mounted.
    await developer.route(local + developerApplications, failOnce, { times: 1 });
    await Promise.all([developer.waitForResponse((r) => r.url() === local + developerApplications && r.status() === 503), submitChange.click()]);
    assert.equal(submissions.length, 2);
    assert.equal(submissions[0], submissions[1]);
    await maintainer.getByRole('button', { name: 'Under review', exact: true }).click();
    await maintainer.getByRole('article').filter({ hasText: 'Request additional permissions' }).getByRole('button', { name: 'Reject' }).click();
    await maintainer.getByRole('textbox', { name: 'Reason for rejection' }).fill('Please resubmit.');
    await maintainer.getByRole('dialog').getByRole('button', { name: 'Reject', exact: true }).click();
    await maintainer.getByText('No applications are awaiting review.').waitFor();
    await maintainer.getByRole('button', { name: 'Reviewed', exact: true }).click();
    await refreshApps.click();
    await ownedApp.getByText('Please resubmit.', { exact: true }).waitFor();
    assert.equal(await ownedApp.count(), 1);
    await submitChange.click();
    await ownedApp.getByText('Under review', { exact: true }).waitFor();
    assert.equal(await ownedApp.count(), 1);
    assert.equal(await ownedApp.getByText('Request additional permissions').count(), 0);
    assert.equal(submissions.length, 3);
    assert.notEqual(submissions[1], submissions[2]);
    await maintainer.getByRole('button', { name: 'Under review', exact: true }).click();
    await maintainer.getByRole('article').filter({ hasText: 'Request additional permissions' }).getByRole('button', { name: 'Approve' }).click();
    await maintainer.getByRole('dialog').getByRole('button', { name: 'Approve', exact: true }).click();
    await maintainer.getByText('No applications are awaiting review.').waitFor();
    await refreshApps.click();
    await ownedApp.getByText('Permission history (2)').waitFor();
    assert.equal(await ownedApp.count(), 1);
    await guideButton.click();
    await guide.getByText('GET /api/desktop-auth/profile', { exact: true }).waitFor();
    await guide.getByText('DELETE /api/desktop-auth/gacha/records/{uid}', { exact: true }).waitFor();
    await guide.getByRole('button', { name: 'Close integration guide' }).click();
    await disableButton.click();
    await developer.getByRole('alertdialog').getByRole('button', { name: 'Disable', exact: true }).click();
    await ownedApp.getByText('Disabled', { exact: true }).waitFor();
    await project.waitFor({ state: 'visible' });
    assert.equal(await guideButton.count(), 0);
    await checkLegacyOwner(maintainer, developer, refreshApps);
    console.log('Developer platform applications, reviews, integration guide, legacy ownership and owner controls passed.');
  } finally {
    await Promise.all([maintainer.close(), developer.close()]);
  }
}

async function checkLegacyOwner(maintainer, developer, refreshApps) {
  const legacy = maintainer.getByRole('article').filter({ hasText: 'Legacy Fixture' });
  const assign = legacy.getByRole('button', { name: 'Assign developer' });
  await assign.click();
  const dialog = maintainer.getByRole('dialog');
  const query = dialog.getByRole('textbox', { name: /user ID or email/ });
  await query.fill('1');
  await query.press('Enter');
  await dialog.getByText('No matching licensed developers.').waitFor();
  await query.fill('member@example.com');
  await query.press('Enter');
  await dialog.getByRole('button', { name: /member@example.com/ }).click();
  await dialog.getByText(desktopClientId, { exact: true }).waitFor();
  await dialog.getByText(/Disabling it immediately ends access for all users/).waitFor();
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await dialog.waitFor({ state: 'hidden' });
  await assign.waitFor();
  await assign.click();
  await query.fill('2');
  await query.press('Enter');
  await dialog.getByRole('button', { name: /member@example.com/ }).click();
  await dialog.getByRole('button', { name: 'Assign developer' }).click();
  await maintainer.getByRole('alert').filter({ hasText: 'Check the owner and developer license' }).waitFor();
  await assign.waitFor();
  await maintainer.setViewportSize({ width: 390, height: 844 });
  await maintainer.getByRole('button', { name: 'Switch language to 简体中文' }).click();
  await legacy.getByRole('button', { name: '关联开发者' }).click();
  await dialog.getByRole('textbox').fill('2');
  await dialog.getByRole('button', { name: '搜索' }).click();
  await dialog.getByRole('button', { name: /member@example.com/ }).click();
  await dialog.getByText(/停用会立即中断所有用户的访问/).waitFor();
  assert.equal(await maintainer.getByText(/请核对应用归属和开发者许可/).count(), 0);
  assert.ok(await dialog.evaluate((el) => el.scrollWidth <= el.clientWidth));
  await maintainer.screenshot({ path: path.join(artifacts, 'desktop-owner-confirm-zh.png'), animations: 'disabled' });
  await dialog.getByRole('button', { name: '关联开发者' }).click();
  await legacy.getByText('member@example.com', { exact: true }).waitFor();
  assert.equal(await legacy.getByRole('button', { name: '关联开发者' }).count(), 0);

  const owned = developer.getByRole('article').filter({ hasText: 'Legacy Fixture' });
  await refreshApps.click();
  await owned.getByRole('button', { name: 'Integration guide' }).waitFor();
  await developer.getByRole('button', { name: 'Switch language to 简体中文' }).click();
  await developer.setViewportSize({ width: 390, height: 844 });
  await owned.getByText('申请新增权限', { exact: true }).click();
  assert.equal(await owned.getByRole('checkbox').count(), 1);
  await owned.getByLabel(/读取你的胡桃通行证邮箱/).check();
  await owned.screenshot({ path: path.join(artifacts, 'desktop-scope-request-zh.png'), animations: 'disabled' });
  assert.ok(await developer.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  await owned.getByRole('button', { name: '提交审核' }).click();
  await owned.getByText('待审核', { exact: true }).waitFor();
  await maintainer.getByRole('button', { name: '已处理', exact: true }).click();
  await maintainer.getByRole('button', { name: '待审核', exact: true }).click();
  await legacy.getByRole('button', { name: '批准', exact: true }).click();
  await dialog.getByRole('button', { name: '批准', exact: true }).click();
  await maintainer.getByText('暂无待审核申请。').waitFor();
  await developer.getByRole('button', { name: '刷新应用状态' }).click();
  await owned.getByText('已获批全部可用权限。').waitFor();
  assert.equal(await owned.count(), 1);
  await owned.getByText('权限申请历史（1）').click();
  assert.equal(await owned.getByText(/读取你的胡桃通行证邮箱/).count(), 2);
  await owned.getByRole('button', { name: '停用' }).click();
  await developer.getByRole('alertdialog').getByRole('button', { name: '停用', exact: true }).click();
  await owned.getByText('已停用', { exact: true }).waitFor();
}

async function checkRegistration(browser, local, errors) {
  const target = '/desktop-authorize/?request=' + 'w'.repeat(43);
  for (const provider of ['password', 'github', 'discord']) {
    const sso = provider !== 'password';
    const label = provider === 'discord' ? 'Discord' : 'GitHub';
    const page = await browser.newPage({ locale: sso ? 'zh-CN' : 'en-US' });
    page.on('pageerror', (error) => errors.push(error.message));
    let cancelled = false;
    await page.route('**' + desktopConsent + '*', async (route) => {
      assert.equal(route.request().method(), 'GET');
      const cookie = (await route.request().allHeaders()).cookie ?? '';
      return route.fulfill(cookie.includes('fixture=user') ? { json: {
        name: 'Fixture', publisher: 'Fixture', scope: 'identity', userId: 2, userName: 'new@example.com',
      } } : { status: 401 });
    });
    await page.route('**' + auth + '/register/**', async route => {
      assert.equal((await route.request().allHeaders())['x-hutao-csrf'], 'fixture-csrf');
      const body = route.request().postDataJSON();
      assert.equal(body.Email, 'new@example.com');
      if (route.request().url().endsWith('/code')) return route.fulfill({ status: 202, json: { requestId: 'a'.repeat(32), retryAfter: 60 } });
      assert.deepEqual(body.Verification, { RequestId: 'a'.repeat(32), Code: '01234567' });
      assert.equal(body.Password, 'fixture-password');
      await page.context().addCookies([{ name: 'fixture', value: 'user', url: local }]);
      return route.fulfill({ status: 204 });
    });
    await page.route('**' + auth + '/' + provider, async route => {
      assert.deepEqual(route.request().postDataJSON(), { ReturnTo: target });
      const next = cancelled ? '/' + provider + '-link/?' : '/?provider=' + provider + '&oauth=cancelled&';
      cancelled = true;
      return route.fulfill({ json: { url: local + next + 'returnTo=' + encodeURIComponent(target) } });
    });
    await page.route('**' + auth + '/' + provider + '/link', async route => {
      if (route.request().method() === 'GET') return route.fulfill({ json: {
        [provider]: 'fixture-provider', email: 'new@example.com', requestId: 'b'.repeat(32),
      } });
      assert.equal((await route.request().allHeaders())['x-hutao-csrf'], 'fixture-csrf');
      assert.deepEqual(route.request().postDataJSON(), { Password: 'fixture-password', RequestId: 'b'.repeat(32) });
      await page.context().addCookies([{ name: 'fixture', value: 'user', url: local }]);
      return route.fulfill({ json: { url: target } });
    });
    try {
      await page.goto(local + target);
      await page.getByRole('link', { name: sso ? '注册胡桃通行证' : 'Create a Snap Hutao Passport' }).click();
      const login = page.getByRole('link', { name: sso ? '已有通行证？登录' : 'Already have a Passport? Sign in' });
      assert.equal(new URL(await login.getAttribute('href'), local).searchParams.get('returnTo'), target);
      if (sso) {
        if (provider === 'discord') await page.setViewportSize({ width: 390, height: 844 });
        await page.getByRole('button', { name: '继续前往 ' + label }).click();
        await page.waitForURL(url => url.searchParams.get('oauth') === 'cancelled');
        await page.getByRole('button', { name: '使用 ' + label + ' 登录' }).click();
        await page.getByText(/已找到使用 new@example.com 的通行证/).waitFor();
        await page.getByText(new RegExp(label + '.*fixture-provider')).waitFor();
        await page.locator('#passport-password').fill('fixture-password');
        await page.getByRole('button', { name: '验证密码并绑定' }).click();
      } else {
        await page.locator('#register-email').fill('new@example.com');
        await page.getByRole('button', { name: 'Send code', exact: true }).click();
        await page.locator('#register-code').fill('01234567');
        await page.locator('#new-password').fill('fixture-password');
        await page.locator('#confirm-password').fill('fixture-password');
        await page.getByRole('button', { name: 'Create account and sign in' }).click();
      }
      await page.waitForURL(local + target);
      await page.getByRole('button', { name: sso ? '授权' : 'Authorize', exact: true }).waitFor();
      await page.goto(local + '/register/?returnTo=' + encodeURIComponent(target));
      await page.waitForURL(local + target);
    } finally {
      await page.close();
    }
  }
}

async function captureGuestHome(page, name) {
  await page.locator('#login button[type="submit"]:enabled').waitFor();
  await page.waitForFunction(() => document.querySelectorAll('.login-providers img').length === 2
    && Array.from(document.images).every(image => image.naturalWidth > 0));
  await page.screenshot({ path: path.join(artifacts, name), fullPage: true, animations: 'disabled' });
}

async function checkMascotMotion(page) {
  const mascot = page.locator('.passport-mascot');
  assert.equal(await mascot.locator('.mascot-kirara').isVisible(), true);
  assert.equal(await mascot.locator('.passport-ghost').isVisible(), true);
  assert.equal(await mascot.locator('.upper-lid').evaluate(el => getComputedStyle(el).opacity), '0');
  assert.equal(await mascot.evaluate(el => el.getAnimations({ subtree: true }).length), 0);
  const still = await frame(0);
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  await page.waitForFunction(() => document.querySelector('.mascot-kirara').getAnimations().length > 0);

  function frame(progress) {
    return mascot.evaluate((el, progress) => {
      const kirara = el.querySelector('.mascot-kirara');
      const duration = kirara.getAnimations()[0]?.effect.getTiming().duration ?? 0;
      for (const animation of el.getAnimations({ subtree: true })) {
        animation.pause();
        animation.currentTime = progress * duration;
      }
      const ghost = el.querySelector('.passport-ghost');
      return {
        kiraraTop: kirara.getBoundingClientRect().top,
        grip: getComputedStyle(el.querySelector('.mascot-grip')).visibility,
        box: el.querySelector('.mascot-box').getBoundingClientRect().toJSON(),
        ghost: { visibility: getComputedStyle(ghost).visibility, right: ghost.getBoundingClientRect().right },
        lids: [...el.querySelectorAll('.upper-lid, .lower-lid')].map(lid => getComputedStyle(lid).opacity),
        tail: getComputedStyle(el.querySelector('.mascot-tail')).transform,
      };
    }, progress);
  }

  const hidden = await frame(0);
  const rising = await frame(0.12);
  const peek = await frame(0.29);
  const revealed = await frame(0.36);
  const retreating = await frame(0.92);
  const end = await frame(1);
  assert.ok(hidden.kiraraTop > rising.kiraraTop && rising.kiraraTop > revealed.kiraraTop);
  assert.ok(revealed.kiraraTop < retreating.kiraraTop && retreating.kiraraTop < end.kiraraTop);
  assert.equal(end.kiraraTop, hidden.kiraraTop);
  assert.equal(still.kiraraTop, revealed.kiraraTop);
  assert.equal(rising.grip, 'hidden');
  assert.equal(revealed.grip, 'visible');
  assert.equal(retreating.grip, 'hidden');
  for (const pose of [hidden, rising, revealed, retreating, end]) assert.deepEqual(pose.box, still.box);
  assert.deepEqual(hidden.lids, ['0', '0']);
  assert.deepEqual(rising.lids, ['1', '1']);
  assert.deepEqual(revealed.lids, hidden.lids);
  assert.notEqual(hidden.tail, revealed.tail);
  assert.equal(hidden.ghost.visibility, 'hidden');
  assert.equal(peek.ghost.visibility, 'visible');
  assert.equal(revealed.ghost.visibility, 'visible');
  assert.ok(hidden.ghost.right < peek.ghost.right && peek.ghost.right < revealed.ghost.right);
  assert.deepEqual(retreating.ghost, hidden.ghost);

  const hitArea = mascot.locator('.mascot-hover');
  const kirara = mascot.locator('.mascot-kirara');
  await frame(0.36);
  const beforeTouch = await kirara.evaluate(el => el.getAnimations()[0].currentTime);
  await hitArea.dispatchEvent('pointerover', { pointerType: 'touch' });
  assert.equal(await kirara.evaluate(el => el.getAnimations()[0].currentTime), beforeTouch);
  await hitArea.hover();
  await kirara.waitFor({ state: 'hidden' });
  assert.ok(await hitArea.evaluate(el => el.matches(':hover')));
  assert.ok(await mascot.evaluate(el => el.getAnimations({ subtree: true })
    .every(animation => animation.playState === 'paused' && animation.currentTime === 0)));
  assert.equal(await mascot.locator('.passport-ghost').isVisible(), false);
  assert.equal(await mascot.locator('.mascot-tail-tuck').isVisible(), false);

  await page.mouse.move(0, 0);
  await kirara.waitFor({ state: 'visible' });
  assert.ok(await kirara.evaluate(el => el.getAnimations()[0].playState === 'running'));
  // Interrupt the return before she has finished climbing out.
  await hitArea.hover();
  await kirara.waitFor({ state: 'hidden' });
  await page.mouse.move(0, 0);
  await mascot.locator('.mascot-grip').waitFor({ state: 'visible' });
  assert.deepEqual(await mascot.locator('.mascot-box').boundingBox(), {
    x: still.box.x, y: still.box.y, width: still.box.width, height: still.box.height,
  });
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await hitArea.hover();
  assert.equal(await mascot.evaluate(el => el.getAnimations({ subtree: true }).length), 0);
  assert.equal(await kirara.isVisible(), true);
  await page.mouse.move(0, 0);
}

const avatarSource = /^https:\/\/(?:www\.gravatar\.com|q1\.qlogo\.cn)\//;
const avatarImage = {
  contentType: 'image/svg+xml',
  body: '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 7 7"><rect width="7" height="7" fill="#ecebfc"/><path fill="#6365b6" d="M1 1h2v2H1zm3 0h2v2H4zM2 4h3v1H2zm1 1h1v1H3z"/></svg>',
};

async function checkLandingAvatars(browser, local, errors) {
  const page = await browser.newPage({ locale: 'zh-CN' });
  page.on('pageerror', error => errors.push(error.message));
  const avatar = page.locator('.passport-identity .account-avatar');
  const image = avatar.locator('img');
  const hash = require('node:crypto').createHash('sha256').update('member@example.com').digest('hex');
  const qqAvatar = 'https://q1.qlogo.cn/g?b=qq&nk=123456789&s=640';
  try {
    await page.route(avatarSource, route => route.fulfill(avatarImage));
    for (const [userName, expected] of [
      ['Member@Example.com', 'https://www.gravatar.com/avatar/' + hash + '?d=identicon&s=128'],
      ['123456789@qq.com', qqAvatar],
    ]) {
      await page.route(local + auth + '/session', route => route.fulfill({ json: { userName } }), { times: 1 });
      await page.goto(local + '/');
      await image.evaluate(img => img.decode());
      assert.equal(await image.getAttribute('src'), expected);
      assert.equal(await page.locator('.passport-identity').getByText(userName).count(), 0);
    }
    await page.route(local + auth + '/session', route => route.fulfill({ json: { userName: '123456789@qq.com' } }));
    await page.route(avatarSource, route => route.fulfill({ status: 404 }));
    await Promise.all([page.waitForResponse(r => r.url() === qqAvatar && r.status() === 404), page.reload()]);
    await avatar.locator('svg').waitFor();
    assert.equal(await image.count(), 0);
    await page.getByText('12•••@qq.com', { exact: true }).waitFor();
  } finally {
    await page.close();
  }
}

async function checkLanding(browser, local, errors) {
  const page = await browser.newPage({ locale: 'zh-CN', viewport: { width: 1440, height: 930 }, reducedMotion: 'reduce' });
  page.on('pageerror', error => errors.push(error.message));
  const signOut = page.getByRole('button', { name: '退出登录', exact: true });
  const open = page.getByRole('link', { name: '进入账号后台' });
  const services = page.getByRole('navigation', { name: '云服务' });
  const avatar = page.locator('.passport-identity .account-avatar img');
  const checkGuest = async () => {
    await page.getByRole('heading', { name: '登录绮良良云' }).waitFor();
    await page.getByRole('link', { name: '注册胡桃通行证' }).waitFor();
    assert.equal(await page.locator('main a[href^="/account/"]').count(), 0);
    assert.equal(await signOut.count(), 0);
  };
  try {
    await page.route(avatarSource, route => route.fulfill(avatarImage));
    await page.route(local + auth + '/session', route => route.fulfill({ status: 503 }), { times: 1 });
    await page.goto(local + '/');
    await page.getByRole('button', { name: '重试' }).click();
    await checkGuest();
    await captureGuestHome(page, 'portal-home-zh-desktop.png');
    await checkMascotMotion(page);
    await page.context().addCookies([{ name: 'fixture', value: 'user', url: local }]);
    await page.reload();
    await signOut.waitFor();
    await page.getByText('fi•••@example.com', { exact: true }).waitFor();
    assert.equal(await page.locator('main form').count(), 0);
    assert.equal(await open.getAttribute('href'), '/account/');
    assert.equal(await services.getByRole('link', { name: '祈愿记录' }).getAttribute('href'), '/account/gacha-export/');
    assert.equal(await services.getByRole('link', { name: '使用兑换码' }).getAttribute('href'), '/account/redeem/');
    assert.equal(await services.getByRole('link', { name: /申请开发者许可/ }).getAttribute('href'), '/account/developer-license/');
    assert.equal(await services.getByRole('link').count(), 3);
    const primary = await open.boundingBox();
    const secondary = await signOut.boundingBox();
    assert.ok(secondary.y >= primary.y + primary.height && secondary.x === primary.x && secondary.width === primary.width);
    await avatar.evaluate(img => img.decode());
    await page.screenshot({ path: path.join(artifacts, 'portal-home-account-zh-desktop.png'), fullPage: true });

    await page.route(local + auth + '/logout', route => route.fulfill({ status: 503 }), { times: 1 });
    await signOut.click();
    await page.getByRole('alert').getByText(/服务暂不可用/).waitFor();
    await page.setViewportSize({ width: 390, height: 844 });
    await signOut.click();
    await checkGuest();
    assert.equal((await page.context().cookies()).some(cookie => cookie.name === 'fixture'), false);

    await captureGuestHome(page, 'portal-home-zh-mobile.png');
    await page.getByRole('button', { name: '切换明暗主题' }).click();
    await page.route(local + auth + '/session', route => route.fulfill({ json: {
      userName: 'developer@example.com', isMaintainer: true, isLicensedDeveloper: true,
    } }), { times: 1 });
    await page.goto(local + '/?returnTo=' + encodeURIComponent(desktopPage));
    assert.equal(await open.getAttribute('href'), desktopPage);
    await services.getByRole('link', { name: '我的应用' }).waitFor();
    await services.getByRole('link', { name: '系统设置' }).waitFor();
    assert.equal(await services.getByText(/申请开发者许可/).count(), 0);
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    await avatar.evaluate(img => img.decode());
    await page.screenshot({ path: path.join(artifacts, 'portal-home-account-zh-mobile-dark.png'), fullPage: true });
    await checkMascotMotion(page);
    // The session no longer exists when the sign-out request reaches the server.
    await signOut.click();
    await checkGuest();
    assert.equal(new URL(page.url()).searchParams.get('returnTo'), desktopPage);
    console.log('Home page guest, account, developer and maintainer actions, logout retry and expiration passed.');
  } finally {
    await page.close();
  }
}

async function checkLoginCard(browser, local, errors) {
  const page = await browser.newPage({ locale: 'zh-CN', viewport: { width: 1440, height: 900 } });
  page.on('pageerror', error => errors.push(error.message));
  let discord = false;
  await page.route(local + auth + '/providers', route => route.fulfill({ json: { github: true, discord } }));
  await page.route(local + '/Turnstile/Config', route => route.fulfill({ json: {
    data: { Required: true, Enabled: true, SiteKey: 'fixture' },
  } }));
  await page.route('https://challenges.cloudflare.com/turnstile/v0/api.js?**', route => route.fulfill({
    contentType: 'text/javascript',
    body: `
      window.turnstile = {
        render: (target, options) => {
          const box = document.createElement('div');
          box.style.cssText = options.size === 'compact' ? 'width:150px;height:140px' : 'width:100%;min-width:300px;height:65px';
          box.hidden = true;
          target.replaceChildren(box);
          window.widget = {
            size: options.size,
            fail: () => options['error-callback'](),
            timeout: () => { box.hidden = true; options['timeout-callback'](); },
            interact: () => { box.hidden = false; options['before-interactive-callback'](); },
            complete: () => { box.hidden = true; options.callback('fixture'); options['after-interactive-callback'](); },
            expire: () => options['expired-callback'](),
          };
          return 'fixture';
        },
        reset() { window.didReset = true; },
        remove() { window.previous = window.widget; delete window.widget; }
      };
      window.hutaoTurnstileReady();
    `,
  }));
  try {
    const card = page.locator('.login-face').first();
    const submit = card.locator('[type=submit]');
    const retry = card.getByRole('button', { name: '重试' });
    await page.goto(local + '/');
    await page.waitForFunction(() => window.widget?.size === 'flexible');
    await card.getByText('使用 GitHub 登录').waitFor();
    const initialHeight = (await card.boundingBox()).height;
    await page.evaluate(() => { window.widget.interact(); window.widget.timeout(); });
    await card.getByText('等待完成人机验证…').waitFor();
    assert.equal(await retry.count(), 0);
    await page.evaluate(() => window.widget.fail());
    await retry.waitFor();
    assert.equal(await submit.isDisabled(), true);
    assert.equal(await card.getByRole('button', { name: '使用 GitHub 登录' }).isEnabled(), true);
    assert.equal((await card.boundingBox()).height, initialHeight);
    await card.screenshot({ path: path.join(artifacts, 'login-retry-zh.png'), animations: 'disabled' });
    await page.evaluate(() => window.widget.interact());
    await retry.waitFor({ state: 'hidden' });
    assert.equal((await card.boundingBox()).height, initialHeight);
    await page.evaluate(() => window.widget.complete());
    await card.getByText('人机验证已通过').waitFor();
    assert.equal(await submit.isEnabled(), true);
    await page.evaluate(() => window.widget.expire());
    await page.waitForFunction(() => window.didReset);
    assert.equal(await submit.isDisabled(), true);
    await page.evaluate(() => window.widget.fail());
    await retry.click();
    await page.waitForFunction(() => window.previous && window.widget);
    await page.evaluate(() => window.previous.complete());
    assert.equal(await submit.isDisabled(), true);
    await page.evaluate(() => window.widget.complete());
    await card.getByText('人机验证已通过').waitFor();
    await card.getByRole('button', { name: '显示密码' }).click();
    assert.equal(await card.locator('#password').getAttribute('type'), 'text');
    await card.getByRole('button', { name: '隐藏密码' }).click();
    assert.equal(await card.locator('#password').getAttribute('type'), 'password');

    discord = true;
    await page.reload();
    await card.getByText('Discord', { exact: true }).waitFor();
    await page.waitForFunction(() => window.widget);
    await page.evaluate(() => window.widget.complete());
    await card.getByText('人机验证已通过').waitFor();
    await card.screenshot({ path: path.join(artifacts, 'login-verified-zh.png'), animations: 'disabled' });
    for (const width of [390, 375, 320]) {
      await page.setViewportSize({ width, height: 844 });
      await page.waitForFunction(size => window.widget?.size === size, width === 320 ? 'compact' : 'flexible');
      await page.evaluate(() => window.widget.interact());
      await card.locator('.verification-widget > div').waitFor();
      assert.equal(await card.evaluate(el => el.scrollWidth <= el.clientWidth), true);
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    }
    console.log('Login card, Turnstile recovery, retry, responsive widths and password visibility passed.');
  } finally {
    await page.close();
  }
}

async function main() {
  await fs.access(path.join(output, 'index.html'));
  await fs.mkdir(artifacts, { recursive: true });
  let downloaded = 0;
  let failDownload = true;
  let licenseSubmitted = 0;
  const licenseApplications = [];
  const licensedDevelopers = new Set();
  const appRequests = [];
  let discordSettings = { enabled: false, configured: true, revision: 'initial-discord' };
  let githubSettings = { enabled: false, configured: true, revision: 'initial' };
  let turnstile = { enabled: false, siteKey: 'fixture-key', allowedHostnames: ['fixture.example.com'], hasSecret: true, revision: 'turnstile-initial' };
  let failedPasswordToken;
  let conflict = true;
  let endpointEnabled = false;
  let revision = 'initial';
  let failPolicyRefresh = false;
  let failRuleSave = true;
  let ruleWrites = 0;
  let profileVerified = false;
  const resetRequest = '1'.repeat(32);
  const profileRequest = '2'.repeat(32);
  const emailCode = '12345678';
  const userRows = [
    { id: 1, userName: 'admin@example.com', isMaintainer: true, isLicensedDeveloper: false, gachaLogExpireAt: 0, cdnExpireAt: 0 },
    { id: 2, userName: 'member@example.com', isMaintainer: false, isLicensedDeveloper: false, gachaLogExpireAt: 0, cdnExpireAt: 0 },
  ];
  let recovery = null;
  const history = [];
  const recoveryCode = 'A'.repeat(64);
  const grantReceipts = new Map();
  const bulkRequests = [];
  let desktopApp;
  let desktopGrant = false;
  const desktopRequests = new Set([desktopRequest, desktopApprovalRequest, desktopCustomApprovalRequest, desktopCustomDenialRequest]);
  const desktopCallbacks = [];
  const callback = http.createServer((request, response) => {
    if (request.url.startsWith('/hutao/callback?')) desktopCallbacks.push(request.url);
    response.writeHead(200, { 'Content-Type': 'text/plain' }).end('Desktop callback received');
  });
  await new Promise((resolve) => callback.listen(0, '127.0.0.1', resolve));
  const localCallback = 'http://127.0.0.1:' + callback.address().port + '/hutao/callback';
  const server = http.createServer(async (request, response) => {
    try {
      const url = new URL(request.url, 'http://localhost');
      const route = url.pathname;
      const cookies = request.headers.cookie ?? '';
      const otherMaintainer = cookies.includes('fixture=admin2');
      const maintainer = otherMaintainer || cookies.includes('fixture=admin');
      const actorId = otherMaintainer ? 3 : maintainer ? 1 : 2;
      const signedIn = maintainer || cookies.includes('fixture=user');
      if (Object.hasOwn(paths, route)) {
        response.writeHead(302, { Location: '/' + paths[route] }).end();
        return;
      }
      if (route === auth + '/providers') return json(response, 200, { github: true, discord: true });
      if (route === auth + '/session') {
        if (!signedIn) return json(response, 401);
        return json(response, 200, {
          userId: actorId, userName: 'fixture@example.com', isMaintainer: maintainer, isLicensedDeveloper: licensedDevelopers.has(actorId),
          gachaLogExpireAt: '2025-01-01T00:00:00Z', cdnExpireAt: '1970-01-01T00:00:00Z',
        });
      }
      if (route === auth + '/antiforgery') return json(response, 200, { token: 'fixture-csrf' });
      if (route === auth + '/password-reset/code') {
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        assert.equal(body.Email, 'recovery@example.com');
        assert.match(body.TurnstileToken, /^fixture-web_password_reset-\d+$/);
        return json(response, 202, { requestId: resetRequest, retryAfter: 60 });
      }
      if (route === auth + '/password-reset') {
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        assert.deepEqual(await readBody(request), {
          Email: 'recovery@example.com', Password: 'new-fixture-password',
          Verification: { RequestId: resetRequest, Code: emailCode },
        });
        return json(response, 204);
      }
      if (route === auth + '/login') {
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        if (turnstile.enabled) assert.match(body.TurnstileToken, /^fixture-web_login-\d+$/);
        else assert.equal(body.TurnstileToken, undefined);
        if (body.Password !== 'fixture-password') {
          failedPasswordToken = body.TurnstileToken;
          return json(response, 401, { error: 'invalidLogin' });
        }
        if (failedPasswordToken) {
          assert.notEqual(body.TurnstileToken, failedPasswordToken);
          failedPasswordToken = undefined;
        }
        const who = body.UserName === 'admin@example.com' ? 'admin' : 'user';
        return json(response, 204, undefined, { 'Set-Cookie': 'fixture=' + who + '; Path=/; HttpOnly' });
      }
      if (route === auth + '/github') {
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        if (body.ReturnTo === desktopPage) return json(response, 200, { url: '/fixture/desktop-github' });
        assert.equal(body.ReturnTo, '/account/gacha-export/');
        assert.equal(body.TurnstileToken, undefined);
        return json(response, 200, { url: '/?oauth=cancelled&returnTo=%2Faccount%2Fgacha-export%2F' });
      }
      if (route === auth + '/logout') {
        assert.equal(request.method, 'POST');
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        if (!signedIn) return json(response, 401);
        return json(response, 204, undefined, { 'Set-Cookie': 'fixture=; Path=/; Max-Age=0' });
      }
      if (route === '/fixture/desktop-github') {
        return response.writeHead(302, { Location: desktopPage, 'Set-Cookie': 'fixture=user; Path=/; HttpOnly' }).end();
      }
      if (route === desktopManagement + '/' + desktopClientId + '/owner') {
        assert.equal(maintainer, true);
        assert.equal(request.method, 'PUT');
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        assert.ok(desktopApp && !desktopApp.disabledAt && licensedDevelopers.has(2));
        assert.deepEqual(await readBody(request), { UserId: 2, UserName: 'member@example.com', OwnerRevision: desktopApp.ownerRevision });
        if (desktopApp.ownerRevision === firstOwnerRevision) {
          // Simulate another assignment and account deletion between opening and confirming.
          desktopApp.ownerRevision = '84fbc631-a932-40ac-ad82-e19d76315e52';
          return json(response, 409, { error: 'desktopOwnerConflict' });
        }
        appRequests.push({ ...desktopApp, id: 'legacy-registration', status: 'approved', userId: 2, account: 'member@example.com' });
        desktopApp = undefined;
        return json(response, 204);
      }
      if (route === desktopManagement || route === desktopManagement + '/' + desktopClientId + '/disable') {
        if (!maintainer) return json(response, 403);
        if (request.method === 'GET') return json(response, 200, [
          ...(desktopApp ? [desktopApp] : []),
          ...appRequests.filter((app) => app.clientId && !app.kind).map((app) => ({ ...app, owner: app.account, ownerId: app.userId })),
        ]);
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        if (route.endsWith('/disable')) {
          desktopApp.disabledAt = new Date().toISOString();
          return json(response, 204);
        }
        const body = await readBody(request);
        assert.deepEqual(body, {
          Name: 'Wish Fixture', Publisher: 'Test Publisher', ProjectUrl: 'https://example.com/wish',
          RedirectUri: 'http://127.0.0.1/hutao/callback', Scope: 'identity profile gacha.read gacha.upload gacha.delete',
        });
        desktopApp = {
          clientId: desktopClientId, name: body.Name, publisher: body.Publisher, projectUrl: body.ProjectUrl,
          redirectUri: body.RedirectUri, scope: body.Scope,
        };
        return json(response, 201, { clientId: desktopClientId });
      }
      if (route === desktopGrants || route === desktopGrants + '/' + desktopClientId) {
        if (!signedIn) return json(response, 401);
        if (request.method === 'GET') return json(response, 200, desktopGrant ? [desktopApp] : []);
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        assert.equal(request.method, 'DELETE');
        desktopGrant = false;
        return json(response, 204);
      }
      if (route.startsWith(desktopConsent)) {
        if (!signedIn) return json(response, 401);
        const authorizationId = route.slice(desktopConsent.length);
        if (!desktopRequests.has(authorizationId)) return json(response, 404, { error: 'desktopRequestExpired' });
        const scope = authorizationId === desktopApprovalRequest ? desktopApp.scope
          : authorizationId === desktopCustomApprovalRequest ? 'identity gacha.delete' : 'identity gacha.read gacha.upload';
        if (request.method === 'GET') return json(response, 200, { ...desktopApp, scope, userId: actorId, userName: 'fixture@example.com' });
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        assert.equal(body.UserId, actorId);
        assert.equal(body.DisplayedScope, body.Approve ? scope : undefined);
        desktopRequests.delete(authorizationId);
        const openApp = authorizationId === desktopCustomApprovalRequest || authorizationId === desktopCustomDenialRequest;
        if (!openApp) desktopGrant = body.Approve;
        const callback = (openApp ? desktopCustomUri : localCallback) + (body.Approve ? '?code=fixture-code' : '?error=access_denied') + '&state=fixture-state';
        return json(response, 200, { callback, openApp });
      }
      if (route.startsWith(account + '/profile')) {
        if (!signedIn) return json(response, 401);
        if (request.method !== 'GET') assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        if (route === account + '/profile') {
          return json(response, 200, { email: 'fixture@example.com', emailVerified: profileVerified, hasPassword: true, githubLinked: true });
        }
        if (route === account + '/profile/code') {
          assert.deepEqual(await readBody(request), { Purpose: 'verifyEmail', Locale: 'en' });
          return json(response, 202, { requestId: profileRequest, retryAfter: 60 });
        }
        if (route === account + '/profile/verify-email') {
          assert.deepEqual(await readBody(request), { RequestId: profileRequest, Code: emailCode });
          profileVerified = true;
          return json(response, 204);
        }
      }
      if (route === account + '/gacha-export') {
        if (!signedIn) return json(response, 401);
        if (request.method === 'GET') return json(response, 200, [{ Uid: '100000002', ItemCount: archive.length }, { Uid: '100000003', ItemCount: 1 }]);
        assert.deepEqual(await readBody(request), { Uids: ['100000002', '100000003'] });
        if (failDownload) {
          failDownload = false;
          return json(response, 503, { error: 'unavailable' });
        }
        downloaded++;
        return json(response, 200, { info: { version: 'v4.1' } }, { 'Content-Disposition': 'attachment; filename=SnapHutao-UIGF-20261206-121000.json' });
      }
      if (route.startsWith(account + '/gacha-records/')) {
        if (!signedIn) return json(response, 401);
        if (route.endsWith('/100000003')) return json(response, 200, { Items: [wishRecord(31, 99999999, 200, '2025-01-01T00:00:00Z')], NextBeforeId: null });
        assert.ok(route.endsWith('/100000002'));
        if (!url.searchParams.has('beforeId')) return json(response, 200, { Items: archive.slice(0, 25), NextBeforeId: archive[24].Id });
        assert.equal(url.searchParams.get('beforeId'), archive[24].Id);
        return json(response, 200, { Items: archive.slice(25), NextBeforeId: null });
      }
      if (route === account + '/redeem') {
        assert.deepEqual(await readBody(request), { Code: 'FIXTURE-CODE' });
        return json(response, 200, { type: 1, days: 7, expiresAt: '2027-01-05T00:00:00Z' });
      }
      if (route === '/Turnstile/Config') return json(response, 200, { data: {
        Required: turnstile.enabled, Enabled: turnstile.enabled, SiteKey: turnstile.enabled ? turnstile.siteKey : null,
      } });
      if (route === account + '/developer-license') {
        if (!signedIn) return json(response, 401);
        const application = licenseApplications.findLast((item) => item.userId === actorId);
        if (request.method === 'GET') return json(response, 200, {
          isLicensedDeveloper: licensedDevelopers.has(actorId), githubUsername: actorId === 2 ? 'linked-fixture' : null,
          application: application && { status: application.status, rejectionReason: application.rejectionReason },
        });
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        assert.deepEqual(body, {
          ApplicantName: 'Fixture Developer', GithubUsername: 'edited-fixture', ProjectUrl: 'https://example.com/open-source',
          ProjectRole: 'other', OpenSourceLicense: true, NoGameCheating: true, ResourceCopyright: true,
        });
        if (application?.status === 'pending') return json(response, 409, { error: 'licensePending' });
        licenseApplications.push({
          id: String(++licenseSubmitted), userId: actorId, account: actorId === 2 ? 'fixture@example.com' : 'admin@example.com',
          applicantName: body.ApplicantName, githubUsername: body.GithubUsername, projectUrl: body.ProjectUrl,
          projectRole: body.ProjectRole, openSourceLicense: true, noGameCheating: true, resourceCopyright: true, status: 'pending',
        });
        return json(response, 204);
      }
      if (route === licenseQueue || route.startsWith(licenseQueue + '/')) {
        if (!maintainer) return json(response, 403);
        if (request.method === 'GET') {
          const processed = new URL(request.url, 'http://localhost').searchParams.get('processed') === 'true';
          return json(response, 200, { items: licenseApplications.filter((item) => (item.status !== 'pending') === processed) });
        }
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const item = licenseApplications.find(({ id }) => route === licenseQueue + '/' + id + '/review');
        assert.equal(item.status, 'pending');
        const { Approve, Reason } = await readBody(request);
        item.status = Approve ? 'approved' : 'rejected';
        if (Approve) licensedDevelopers.add(item.userId);
        else item.rejectionReason = Reason;
        return json(response, 204);
      }
      if (route === developerApplications || route.startsWith(developerApplications + '/')) {
        if (!licensedDevelopers.has(actorId)) return json(response, 403);
        if (request.method === 'GET') return json(response, 200, appRequests.filter((app) => app.userId === actorId).reverse());
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        if (route.endsWith('/disable')) {
          const owned = appRequests.find((app) => app.userId === actorId && route === developerApplications + '/' + app.clientId + '/disable');
          assert.equal(owned.status, 'approved');
          owned.status = 'disabled';
          owned.disabledAt = new Date().toISOString();
          return json(response, 204);
        }
        if (route.endsWith('/scope-requests')) {
          const original = appRequests.find((app) => !app.kind && app.userId === actorId &&
            route === developerApplications + '/' + app.clientId + '/scope-requests');
          const { SubmissionId, Scope } = await readBody(request);
          assert.equal(Scope, original.clientId === desktopClientId ? 'profile' : 'profile gacha.delete');
          appRequests.push({ ...original, id: SubmissionId, kind: 'scopeChange', scope: Scope, status: 'pending',
            currentScope: undefined, createdAt: new Date().toISOString() });
          return json(response, 201, { id: SubmissionId });
        }
        const { SubmissionId, Application } = await readBody(request);
        assert.match(SubmissionId, /^[a-f0-9-]{36}$/);
        if (Application.RedirectUri === 'http://localhost/callback') return json(response, 400, { error: 'desktopInvalidRedirect' });
        assert.deepEqual(Application, {
          Name: 'Developer Fixture', Publisher: 'Fixture Studio', ProjectUrl: 'https://example.com/developer',
          RedirectUri: desktopCustomUri, Scope: 'identity',
        });
        appRequests.push({
          id: SubmissionId, userId: actorId, account: 'fixture@example.com', name: Application.Name, publisher: Application.Publisher,
          projectUrl: Application.ProjectUrl, redirectUri: Application.RedirectUri, scope: Application.Scope, status: 'pending',
        });
        return json(response, 201, { id: SubmissionId });
      }
      if (route === desktopManagement + '/requests' || route.startsWith(desktopManagement + '/requests/')) {
        if (!maintainer) return json(response, 403);
        if (request.method === 'GET') {
          const query = new URL(request.url, 'http://localhost').searchParams;
          const processed = query.get('processed') === 'true';
          const page = Number(query.get('page') ?? '1');
          const matches = appRequests.filter((app) => (app.status !== 'pending') === processed);
          return json(response, 200, { items: matches.slice((page - 1) * 25, page * 25), hasNext: matches.length > page * 25 });
        }
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const item = appRequests.find((app) => route === desktopManagement + '/requests/' + app.id + '/review');
        assert.equal(item.status, 'pending');
        const { Approve, Reason, ReviewedScope, DisplayedScope } = await readBody(request);
        assert.equal(DisplayedScope, Approve ? item.scope : undefined);
        item.status = Approve ? 'approved' : 'rejected';
        if (Approve && item.kind === 'scopeChange') {
          assert.equal(ReviewedScope, item.scope);
          const original = appRequests.find((app) => !app.kind && app.clientId === item.clientId);
          original.currentScope = original.scope + ' ' + item.scope;
        } else if (Approve) item.clientId = developerClientId;
        else item.rejectionReason = Reason;
        return json(response, 204);
      }
      if (route === bulkGrant || route === users + '/2/benefit-grants') {
        if (!maintainer) return json(response, 403);
        if (request.method === 'GET') {
          const receipts = [...grantReceipts.values()].filter((receipt) => receipt.actorId === actorId && receipt.route === route);
          return json(response, 200, receipts);
        }

        assert.equal(request.method, 'POST');
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const { operationId, service, days } = await readBody(request);
        assert.match(operationId, /^[a-f0-9-]{36}$/);
        const allUsers = route === bulkGrant;
        if (allUsers) bulkRequests.push(operationId);
        const receipt = grantReceipts.get(operationId);
        if (receipt) {
          return receipt.actorId === actorId && receipt.route === route && receipt.service === service && receipt.days === days
            ? json(response, 200, receipt) : json(response, 409, { error: 'grantOperationConflict' });
        }
        assert.deepEqual({ service, days }, allUsers ? { service: 'cdn', days: 3 } : { service: 'gachaLog', days: 5 });
        const targets = allUsers ? userRows : [userRows[1]];
        const field = service === 'cdn' ? 'cdnExpireAt' : 'gachaLogExpireAt';
        for (const target of targets) target[field] = Math.max(1796550000, target[field]) + days * 86400;
        const result = {
          operationId, service, days, actorId, route, createdAt: 1796550000,
          affectedUsers: targets.length, expiresAt: allUsers ? null : targets[0][field],
        };
        grantReceipts.set(operationId, result);
        return json(response, 200, result);
      }
      if (route.startsWith(users + '/')) {
        if (!maintainer) return json(response, 403);
        if (request.method !== 'GET') assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        if (route === users + '/search') {
          const body = await readBody(request);
          if (body.developer === true && (body.userId || body.email)) {
            const items = userRows.filter((user) => licensedDevelopers.has(user.id)
              && (body.userId === user.id || user.userName.includes(body.email)));
            return json(response, 200, { items, total: items.length, page: body.page, pageSize: 25 });
          }
          const items = userRows.filter((user) => body.maintainer === undefined || user.isMaintainer === body.maintainer);
          return json(response, 200, { items, total: items.length, page: body.page, pageSize: 25 });
        }
        if (route === users + '/2/developer') {
          assert.deepEqual(await readBody(request), { enabled: true, revision: 'fixture-revision', reason: 'Reviewed project' });
          userRows[1].isLicensedDeveloper = true;
          history.push({ id: 1, action: 'developerGranted', actorId: 1, reason: 'Reviewed project', createdAt: 1796550000 });
          return json(response, 204);
        }
        if (route === users + '/2/email-recovery') {
          assert.deepEqual(await readBody(request), { address: 'new@example.com', currentAddress: 'member@example.com', reason: 'Support case' });
          recovery = { revision: 'fixture-recovery', status: 'pending', expiresAt: 1796551800 };
          return json(response, 204);
        }
        const user = userRows.find((item) => route === users + '/' + item.id);
        if (user) return json(response, 200, { account: { ...user, revision: 'fixture-revision', githubLinked: false }, recovery: user.id === 2 ? recovery : null, history: user.id === 2 ? history : [] });
        return json(response, 404);
      }
      if (route === '/api/web/email-recovery/confirm') {
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        assert.deepEqual(await readBody(request), { code: recoveryCode });
        return json(response, 204);
      }
      if (route === '/api/web/maintenance/settings/github') {
        if (!maintainer) return json(response, 403);
        if (request.method === 'GET') return json(response, 200, githubSettings);
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        assert.equal(body.Revision, githubSettings.revision);
        githubSettings = { ...githubSettings, enabled: body.Enabled, revision: 'saved' };
        return json(response, 204);
      }
      if (route === '/api/web/maintenance/settings/discord') {
        if (!maintainer) return json(response, 403);
        if (request.method === 'GET') return json(response, 200, discordSettings);
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        assert.equal(body.Revision, discordSettings.revision);
        discordSettings = { ...discordSettings, enabled: body.Enabled, revision: 'saved' };
        return json(response, 204);
      }
      if (route === '/api/web/maintenance/turnstile') {
        if (!maintainer) return json(response, 403);
        if (request.method === 'GET') return json(response, 200, turnstile);
        assert.equal(request.headers['x-hutao-csrf'], 'fixture-csrf');
        const body = await readBody(request);
        assert.equal(body.Revision, turnstile.revision);
        assert.equal(body.Enabled, false);
        assert.equal(body.SiteKey, 'changed-public-key');
        assert.equal(body.SecretKey, 'fixture-new-secret');
        assert.deepEqual(body.AllowedHostnames, ['new.example.com']);
        turnstile = { enabled: false, siteKey: body.SiteKey, allowedHostnames: body.AllowedHostnames, hasSecret: true, revision: 'turnstile-saved' };
        return json(response, 204);
      }
      if (route === ua + '/rules/rule' && request.method === 'PUT' && maintainer) {
        ruleWrites++;
        if (failRuleSave) {
          failRuleSave = false;
          return json(response, 503, { error: 'unavailable' });
        }
        failPolicyRefresh = true;
        return json(response, 204);
      }
      if (route === ua) {
        if (!maintainer) return json(response, 403);
        if (failPolicyRefresh) {
          failPolicyRefresh = false;
          return json(response, 503);
        }
        return json(response, 200, {
          enabled: true, revision, rules: [{ Id: 'rule', ClientName: 'Snap Hutao', Mode: 'Range', MinimumVersion: '1.0.0', MaximumVersion: '2.0.0', IncludeMinimum: true, IncludeMaximum: true }],
          endpoints: [{ id: 'GET /GachaLog/Entries', enabled: endpointEnabled, desktopBranchOnly: false },
            { id: 'POST /Redeem/Use', enabled: false, desktopBranchOnly: true }],
        });
      }
      if (route === ua + '/endpoints') {
        if (conflict) {
          conflict = false;
          revision = 'latest';
          return json(response, 409, { error: 'policyConflict' });
        }
        const body = await readBody(request);
        assert.equal(body.Revision, 'latest');
        endpointEnabled = body.Enabled;
        return json(response, 204);
      }
      if (route === docs) return response.writeHead(200).end('Hutao API Documentation');
      if (route === '/favicon.ico') {
        const icon = await fs.readFile(path.resolve(__dirname, '../../Snap.Hutao.Server/wwwroot/favicon.ico'));
        return response.writeHead(200, { 'Content-Type': 'image/x-icon' }).end(icon);
      }
      const requested = decodeURIComponent(route);
      const file = path.resolve(output, '.' + requested + (requested.endsWith('/') ? 'index.html' : ''));
      if (!file.startsWith(output + path.sep)) return response.writeHead(404).end();
      const extension = path.extname(file);
      const types = { '.html': 'text/html; charset=utf-8', '.txt': 'text/plain', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png' };
      const content = await fs.readFile(file);
      response.writeHead(200, { 'Content-Type': types[extension] ?? 'application/octet-stream' }).end(content);
    } catch (error) {
      if (error.code !== 'ENOENT') console.error(error);
      response.writeHead(error.code === 'ENOENT' ? 404 : 500).end();
    }
  });

  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const local = 'http://127.0.0.1:' + server.address().port;
  let browser;
  const errors = [];
  try {
    browser = await chromium.launch();
    if (!sequenceOnly && !developerOnly && !desktopOnly && !process.argv.includes('--registration')) {
      await checkLanding(browser, local, errors);
      await checkLandingAvatars(browser, local, errors);
      await checkLoginCard(browser, local, errors);
      if (process.argv.includes('--login')) {
        assert.deepEqual(errors, []);
        return;
      }
    }
    if (!sequenceOnly && !developerOnly && !desktopOnly) {
      await checkRegistration(browser, local, errors);
      if (process.argv.includes('--registration')) {
        assert.deepEqual(errors, []);
        return;
      }
    }
    if (!sequenceOnly && !developerOnly) await checkDesktopAuthorization(browser, local, localCallback, desktopCallbacks, errors);
    if (desktopOnly) {
      assert.deepEqual(errors, []);
      return;
    }
    if (!sequenceOnly) {
      desktopApp = {
        name: 'Legacy Fixture', publisher: 'Fixture Studio', clientId: desktopClientId, ownerRevision: firstOwnerRevision,
        scope: 'identity gacha.read gacha.upload gacha.delete', projectUrl: 'https://example.com/legacy', redirectUri: desktopCustomUri,
      };
      await checkDeveloperPlatform(browser, local, errors);
      if (developerOnly) {
        assert.deepEqual(errors, []);
        return;
      }
      licenseSubmitted = 0;
      licenseApplications.length = 0;
      licensedDevelopers.clear();
      appRequests.length = 0;
    }
    await checkWishSequence(browser, local, errors);
    await checkWishLuckPreview(browser, local, errors);
    if (sequenceOnly) {
      assert.deepEqual(errors, []);
      return;
    }
    await checkAccountLayout(browser, local);
    const languagePage = await browser.newPage({ locale: 'zh-CN', viewport: { width: 1440, height: 930 } });
    languagePage.on('pageerror', (error) => errors.push(error.message));
    await languagePage.goto(local + '/');
    await languagePage.getByRole('heading', { name: /你的胡桃通行证/ }).waitFor();
    await languagePage.getByLabel('邮箱', { exact: true }).waitFor();
    await languagePage.getByRole('heading', { name: '登录绮良良云', exact: true }).waitFor();
    await checkTabTitle(languagePage, '绮良良云', '胡桃云');
    await languagePage.keyboard.press('Tab');
    assert.equal(await languagePage.evaluate(() => document.activeElement.textContent), '跳到主要内容');

    await languagePage.waitForFunction(() => document.documentElement.lang === 'zh-CN');
    await languagePage.evaluate(() => {
      Object.defineProperty(navigator, 'languages', { configurable: true, get: () => ['en-US'] });
      Object.defineProperty(navigator, 'language', { configurable: true, get: () => 'en-US' });
      window.dispatchEvent(new Event('languagechange'));
    });
    await languagePage.getByRole('heading', { name: /Your Passport/ }).waitFor();
    await languagePage.waitForFunction(() => document.documentElement.lang === 'en');
    await languagePage.getByRole('heading', { name: 'Sign in to 绮良良云', exact: true }).waitFor();
    await checkTabTitle(languagePage, '绮良良云', 'Hutao Cloud');
    assert.equal(new URL(languagePage.url()).pathname, '/');
    assert.equal(await languagePage.locator('html').getAttribute('lang'), 'en');
    await languagePage.evaluate(() => {
      Object.defineProperty(navigator, 'languages', { configurable: true, get: () => ['zh-TW'] });
      Object.defineProperty(navigator, 'language', { configurable: true, get: () => 'zh-TW' });
      window.dispatchEvent(new Event('languagechange'));
    });
    await languagePage.getByRole('heading', { name: /你的胡桃通行证/ }).waitFor();
    assert.equal(await languagePage.locator('html').getAttribute('lang'), 'zh-CN');

    await languagePage.getByRole('button', { name: '切换到英语' }).click();
    await languagePage.getByRole('heading', { name: /Your Passport/ }).waitFor();
    assert.equal(await languagePage.evaluate(() => localStorage.getItem('hutao-locale')), 'en');
    await languagePage.evaluate(() => {
      Object.defineProperty(navigator, 'languages', { configurable: true, get: () => ['zh-CN'] });
      Object.defineProperty(navigator, 'language', { configurable: true, get: () => 'zh-CN' });
      window.dispatchEvent(new Event('languagechange'));
    });
    await languagePage.getByRole('heading', { name: /Your Passport/ }).waitFor();
    await languagePage.reload();
    await languagePage.getByRole('heading', { name: /Your Passport/ }).waitFor();
    assert.equal(await languagePage.locator('html').getAttribute('lang'), 'en');

    await languagePage.getByRole('button', { name: 'Switch language to 简体中文' }).click();
    await languagePage.getByRole('heading', { name: /你的胡桃通行证/ }).waitFor();
    assert.equal(await languagePage.evaluate(() => localStorage.getItem('hutao-locale')), 'zh-CN');

    const supportsThemeRipple = await languagePage.evaluate(() =>
      typeof document.startViewTransition === 'function'
      && !window.matchMedia('(prefers-reduced-motion: reduce)').matches,
    );
    const wasDark = await languagePage.evaluate(() => document.documentElement.classList.contains('dark'));
    await languagePage.getByRole('button', { name: '切换明暗主题' }).click();
    await languagePage.waitForFunction((previous) => document.documentElement.classList.contains('dark') !== previous, wasDark);
    assert.equal(await languagePage.evaluate(() => localStorage.getItem('hutao-theme')), wasDark ? 'light' : 'dark');
    if (supportsThemeRipple) {
      await languagePage.waitForFunction(() => document.documentElement.classList.contains('theme-view-transition'));
      const origin = await languagePage.evaluate(() => ({
        x: Number.parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--theme-transition-x')),
        y: Number.parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--theme-transition-y')),
      }));
      assert.ok(origin.x > 0 && origin.x < 1440);
      assert.ok(origin.y > 0 && origin.y < 930);
      await languagePage.waitForFunction(() => !document.documentElement.classList.contains('theme-view-transition'));
    }

    await languagePage.setViewportSize({ width: 768, height: 1024 });
    assert.equal(await languagePage.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
    await languagePage.close();

    turnstile.enabled = true;
    const turnstileScript = 'https://challenges.cloudflare.com/turnstile/v0/api.js?**';
    const serveTurnstile = async (route) => {
      await route.fulfill({ contentType: 'text/javascript', body: `
        window.hutaoFixtureTurnstileCount ??= 0;
        window.hutaoFixtureTurnstileCallbacks ??= [];
        window.hutaoCompleteTurnstile = () => window.hutaoFixtureTurnstileCallbacks.splice(0).forEach((complete) => complete());
        window.turnstile = {
          render: (_, options) => {
            if (!["web_login", "web_password_reset"].includes(options.action)) { throw Error("Unexpected Turnstile action"); }
            const token = "fixture-" + options.action + "-" + ++window.hutaoFixtureTurnstileCount;
            window.hutaoFixtureTurnstileCallbacks.push(() => options.callback(token));
            return token;
          },
          reset() {}, remove() {}
        };
        window.hutaoTurnstileReady();
      ` });
    };
    const discordPage = await browser.newPage({ locale: 'en-US', viewport: { width: 390, height: 844 } });
    discordPage.on('pageerror', (error) => errors.push(error.message));
    await discordPage.route(turnstileScript, serveTurnstile);
    await discordPage.goto(local + '/');
    const discordButton = discordPage.getByRole('button', { name: 'Continue with Discord' });
    assert.equal(await discordButton.isEnabled(), true);
    await discordPage.route(local + auth + '/discord', route => route.fulfill({ json: { url: local + '/?provider=discord&oauth=emailRequired' } }));
    await discordButton.click();
    await discordPage.locator('.login-face').getByText(/Verify your email in Discord/).waitFor();
    await discordPage.close();
    const recoveryPage = await browser.newPage({ locale: 'en-US', viewport: { width: 1280, height: 900 } });
    recoveryPage.on('pageerror', (error) => errors.push(error.message));
    await recoveryPage.route(turnstileScript, serveTurnstile);
    await recoveryPage.route(local + auth + '/providers', route => route.fulfill({ json: { github: true, discord: false } }));
    await recoveryPage.goto(local + '/');
    await recoveryPage.getByRole('button', { name: 'Continue with GitHub' }).waitFor();
    assert.equal(await recoveryPage.getByRole('button', { name: 'Continue with Discord' }).count(), 0);
    await recoveryPage.waitForFunction(() => typeof window.hutaoCompleteTurnstile === 'function');
    await recoveryPage.getByLabel('Email', { exact: true }).fill('recovery@example.com');
    await recoveryPage.getByRole('button', { name: 'Forgot password?' }).press('Enter');
    await recoveryPage.getByRole('heading', { name: 'Reset password', exact: true }).waitFor();
    assert.equal(await recoveryPage.getByRole('button', { name: 'Sign in', exact: true }).count(), 0);
    assert.equal(await recoveryPage.getByLabel('Passport email').inputValue(), 'recovery@example.com');
    await recoveryPage.waitForFunction(() => document.activeElement?.id === 'reset-email');
    await recoveryPage.getByText('Waiting for human verification…').waitFor();
    await recoveryPage.evaluate(() => window.hutaoCompleteTurnstile());
    await recoveryPage.getByRole('button', { name: 'Send code', exact: true }).click();
    await recoveryPage.getByLabel('Verification code', { exact: true }).fill(emailCode);
    await recoveryPage.getByLabel('New password', { exact: true }).fill('new-fixture-password');
    await recoveryPage.getByLabel('Confirm new password', { exact: true }).fill('new-fixture-password');
    await recoveryPage.locator('.login-flip').screenshot({ path: path.join(artifacts, 'portal-password-reset-en-desktop.png'), animations: 'disabled' });
    await recoveryPage.getByRole('button', { name: 'Reset password', exact: true }).click();
    await recoveryPage.getByText('Your password changed. Sign in with your new password.').waitFor();
    await recoveryPage.waitForFunction(() => document.activeElement?.id === 'password');
    assert.equal(await recoveryPage.getByLabel('Email', { exact: true }).inputValue(), 'recovery@example.com');
    await recoveryPage.close();
    const page = await browser.newPage({ locale: 'en-US', viewport: { width: 1440, height: 930 }, acceptDownloads: true });
    await page.clock.install();
    page.on('pageerror', (error) => errors.push(error.message));
    const wishFixture = await mockWishMetadata(page);
    await page.route(turnstileScript, serveTurnstile);
    await page.goto(local + '/');
    await page.getByRole('heading', { name: /Your Passport/ }).waitFor();
    await page.waitForFunction(() => document.documentElement.lang === 'en');
    assert.equal(new URL(page.url()).pathname, '/');
    assert.equal(await page.locator('html').getAttribute('lang'), 'en');
    const waitForLoginVerification = () => page.waitForFunction(() => window.hutaoFixtureTurnstileCallbacks?.length > 0);
    await waitForLoginVerification();
    const githubButton = page.getByRole('button', { name: 'Continue with GitHub' });
    assert.equal(await githubButton.isEnabled(), true);
    const githubMark = page.locator('.github-mark');
    await githubMark.evaluate(image => image.decode());
    assert.equal(await githubMark.evaluate(image => image.naturalWidth > 0), true);
    await page.goto(local + '/gacha-export.html');
    await page.waitForURL((url) => url.pathname === '/' && url.searchParams.has('returnTo'));
    await page.goto(local + '/?returnTo=%2Fen%2Faccount%2Fgacha-export%2F');
    await waitForLoginVerification();
    await githubButton.waitFor({ state: 'visible' });
    assert.equal(await githubButton.isEnabled(), true);
    await githubButton.click();
    await page.getByRole('region', { name: 'Notifications' }).getByRole('status').getByText(/GitHub authorization was cancelled/).waitFor();
    await waitForLoginVerification();
    await page.evaluate(() => window.hutaoCompleteTurnstile());
    await page.getByRole('button', { name: 'Sign in', exact: true }).waitFor({ state: 'visible' });
    await page.getByLabel('Email', { exact: true }).fill('fixture@example.com');
    await page.getByLabel('Password', { exact: true }).fill('wrong-password');
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await page.getByRole('alert').getByText('The email or password is incorrect.').waitFor();
    await waitForLoginVerification();
    await page.evaluate(() => window.hutaoCompleteTurnstile());
    await page.getByLabel('Password', { exact: true }).fill('fixture-password');
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await page.waitForURL('**/account/gacha-export/');
    await page.getByRole('heading', { name: 'Wish history', exact: true }).waitFor();
    assert.equal(await page.getByRole('link', { name: 'User-Agent rules' }).count(), 0);
    assert.equal(await page.getByRole('link', { name: 'System settings' }).count(), 0);
    assert.equal(await page.getByRole('navigation', { name: 'Maintainer tools' }).count(), 0);
    await page.getByRole('button', { name: 'Download UIGF', exact: true }).click();
    assert.equal(await page.getByRole('checkbox', { name: /100000002/ }).isChecked(), true);
    await page.getByRole('checkbox', { name: /100000003/ }).check();
    const exportDialog = page.getByRole('dialog', { name: 'Download UIGF file' });
    await exportDialog.getByRole('button', { name: 'Download UIGF file' }).click();
    await exportDialog.getByRole('alert').getByText('This service is temporarily unavailable. Try again later.').waitFor();
    const download = page.waitForEvent('download');
    await exportDialog.getByRole('button', { name: 'Download UIGF file' }).click();
    assert.equal((await download).suggestedFilename(), 'SnapHutao-UIGF-20261206-121000.json');
    assert.equal(downloaded, 1);
    await exportDialog.getByRole('status').getByText('Download started.').waitFor();
    assert.equal(await exportDialog.getByRole('alert').count(), 0);
    await page.screenshot({ path: path.join(artifacts, 'portal-export-en-desktop.png'), fullPage: true, animations: 'disabled' });
    await checkWishHistory(page, local, wishFixture);
    await page.unroute(metadataHost + '/**');
    await page.unroute('https://sdk.hoyoverse.com/banner.png');
    await page.unroute(untrustedBanner);
    await page.unroute('https://static-tiny.snapgenshin.cn/**');

    await page.getByRole('link', { name: 'Profile', exact: true }).click();
    await page.getByRole('heading', { name: 'Profile', exact: true }).waitFor();
    await page.getByText('Verification pending', { exact: true }).waitFor();
    const verifyCard = page.locator('[data-slot="card"]').filter({ has: page.getByRole('heading', { name: 'Account security' }) });
    await verifyCard.getByRole('button', { name: 'Send code', exact: true }).click();
    await verifyCard.getByLabel('Verification code', { exact: true }).fill(emailCode);
    await verifyCard.getByRole('button', { name: 'Verify email', exact: true }).click();
    await verifyCard.getByText('Verified', { exact: true }).waitFor();
    await page.screenshot({ path: path.join(artifacts, 'portal-profile-en-desktop.png'), fullPage: true });

    await page.getByRole('link', { name: 'Redeem a code' }).click();
    await page.getByLabel('Redemption code').fill('FIXTURE-CODE');
    await page.getByRole('button', { name: 'Redeem code' }).click();
    await page.getByText(/Redeemed 7 days/).waitFor();

    await page.getByRole('link', { name: 'Developer', exact: true }).click();
    await fillLicenseApplication(page);
    await page.getByRole('button', { name: 'Submit application' }).click();
    await page.getByRole('region', { name: 'Notifications' }).getByRole('status').getByText('Developer license application submitted.').waitFor();
    assert.equal(licenseSubmitted, 1);

    assert.equal(await page.getByRole('link', { name: 'User activity' }).count(), 0);
    await page.goto(local + '/account/maintenance/user-activity/');
    await page.getByRole('main').getByText('Your account does not have access.').waitFor();
    assert.equal(await page.getByRole('button', { name: 'Review grant' }).count(), 0);
    await page.goto(local + '/en/account/maintenance/user-agent/');
    await page.getByRole('region', { name: 'Notifications' }).getByRole('alert').getByText('Your account does not have access.').waitFor();
    await page.getByRole('button', { name: 'Sign out' }).click();
    await page.waitForURL((url) => url.pathname === '/');
    await page.goto(local + '/admin/user-agent.html');
    await page.waitForURL((url) => url.pathname === '/' && url.searchParams.has('returnTo'));
    await page.getByLabel('Email', { exact: true }).fill('admin@example.com');
    await page.getByLabel('Password', { exact: true }).fill('fixture-password');
    await waitForLoginVerification();
    await page.evaluate(() => window.hutaoCompleteTurnstile());
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await page.waitForURL('**/account/maintenance/user-agent/');
    const maintainerTools = page.getByRole('navigation', { name: 'Maintainer tools' });
    const regularTools = page.getByRole('navigation', { name: 'Account navigation' });
    await maintainerTools.getByRole('link', { name: 'User-Agent rules' }).waitFor();
    assert.equal(await regularTools.getByRole('link', { name: 'User-Agent rules' }).count(), 0);
    assert.ok((await maintainerTools.boundingBox()).y > (await regularTools.boundingBox()).y);
    await page.unroute(turnstileScript, serveTurnstile);
    await page.reload();
    await maintainerTools.waitFor();
    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByRole('button', { name: 'Account navigation' }).click();
    const accountDrawer = page.getByRole('dialog', { name: 'Your account' });
    const mobileMaintainerTools = accountDrawer.getByRole('navigation', { name: 'Maintainer tools' });
    const mobileRegularTools = accountDrawer.getByRole('navigation', { name: 'Account navigation' });
    await mobileMaintainerTools.getByRole('link', { name: 'Desktop applications' }).waitFor();
    assert.ok((await mobileMaintainerTools.boundingBox()).y > (await mobileRegularTools.boundingBox()).y);
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
    await accountDrawer.getByRole('button', { name: 'Close account navigation' }).click();
    await page.setViewportSize({ width: 1440, height: 930 });
    await page.getByLabel('Search methods or routes').fill('GachaLog');
    assert.equal(await page.getByText('POST /Redeem/Use', { exact: true }).count(), 0);
    const endpointToggle = page.getByRole('switch', { name: 'GET /GachaLog/Entries' });
    await page.getByText('GET /GachaLog/Entries', { exact: true }).click();
    assert.equal(await endpointToggle.getAttribute('aria-checked'), 'false');
    await endpointToggle.click();
    await page.getByText(/Another maintainer changed the policy/).waitFor();
    assert.equal(await endpointToggle.getAttribute('aria-checked'), 'false');
    await endpointToggle.click();
    await page.getByText('Policy saved.').waitFor();
    assert.equal(await endpointToggle.getAttribute('aria-checked'), 'true');
    await page.setViewportSize({ width: 390, height: 320 });
    await page.getByRole('button', { name: 'Edit Snap Hutao' }).click();
    const ruleDialog = page.getByRole('dialog', { name: 'Edit rule' });
    await ruleDialog.getByLabel('Maximum version').fill('3.0.0');
    await ruleDialog.getByRole('button', { name: 'Save rule' }).click();
    await ruleDialog.getByRole('alert').getByText(/This service is temporarily unavailable/).waitFor();
    await ruleDialog.getByRole('button', { name: 'Save rule' }).click();
    await ruleDialog.waitFor({ state: 'hidden' });
    await page.getByRole('region', { name: 'Notifications' }).getByRole('alert').first().getByText(/This service is temporarily unavailable/).waitFor();
    await page.getByRole('button', { name: 'Try again' }).click();
    await page.getByRole('button', { name: 'Edit Snap Hutao' }).waitFor();
    assert.equal(ruleWrites, 2);
    await page.setViewportSize({ width: 1440, height: 930 });
    await page.waitForFunction(() => document.querySelector('header img')?.naturalWidth > 0);
    await page.screenshot({ path: path.join(artifacts, 'portal-maintenance-en-desktop.png'), fullPage: true });

    await maintainerTools.getByRole('link', { name: 'User management' }).click();
    await page.getByRole('row').filter({ hasText: 'member@example.com' }).waitFor();
    const dismiss = page.getByRole('button', { name: 'Dismiss notification' });
    while (await dismiss.count()) await dismiss.first().click();
    const maintainerFilter = page.getByRole('combobox', { name: 'Maintainer', exact: true });
    await maintainerFilter.press('Enter');
    const allOption = page.getByRole('option', { name: 'All', exact: true });
    await allOption.focus();
    await page.keyboard.press('ArrowDown');
    await page.waitForFunction(() => document.activeElement?.getAttribute('role') === 'option' && document.activeElement.textContent.trim() === 'Yes');
    await page.keyboard.press('Enter');
    await maintainerFilter.getByText('Yes', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Search', exact: true }).click();
    await page.getByRole('row').filter({ hasText: 'admin@example.com' }).waitFor();
    assert.equal(await page.getByRole('row').filter({ hasText: 'member@example.com' }).count(), 0);
    await page.getByRole('button', { name: 'Clear filters', exact: true }).click();
    await maintainerFilter.getByText('All', { exact: true }).waitFor();
    await page.getByRole('row').filter({ hasText: 'member@example.com' }).waitFor();
    await page.getByRole('combobox', { name: 'Licensed developer', exact: true }).click();
    await page.getByRole('option', { name: 'All', exact: true }).waitFor();
    await page.screenshot({ path: path.join(artifacts, 'portal-user-filters-en-desktop.png'), animations: 'disabled' });
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'View user 1' }).click();
    await page.getByRole('heading', { name: 'admin@example.com' }).waitFor();
    assert.equal(await page.getByRole('heading', { name: 'Recover sign-in email' }).count(), 0);
    assert.equal(await page.getByRole('switch').count(), 0);
    await page.getByRole('button', { name: 'Back to users' }).click();
    await maintainerFilter.click();
    await page.getByRole('option', { name: 'No', exact: true }).click();
    await page.getByRole('button', { name: 'Search', exact: true }).click();
    await page.getByRole('button', { name: 'View user 2' }).click();
    await page.getByRole('combobox', { name: 'Service', exact: true }).click();
    await page.getByRole('option', { name: 'Cloud wish backups' }).click();
    await page.getByLabel('Days to add').fill('5');
    await page.getByRole('button', { name: 'Grant service time', exact: true }).click();
    const gachaExpiry = page.locator('dl div').filter({ has: page.getByText('Wish backup subscription expires', { exact: true }) });
    await gachaExpiry.getByText(/UTC/).waitFor();
    assert.equal(userRows[1].gachaLogExpireAt, 1796550000 + 5 * 86400);
    assert.equal(userRows[0].gachaLogExpireAt, 0);
    assert.equal(userRows[1].cdnExpireAt, 0);
    await page.locator('#developer-reason').fill('Reviewed project');
    await page.getByRole('button', { name: 'Grant developer license' }).click();
    await page.getByText('Developer license granted', { exact: true }).waitFor();
    await page.getByLabel('New sign-in email').fill('new@example.com');
    await page.locator('#recovery-reason').fill('Support case');
    await page.getByRole('button', { name: 'Send verification email' }).click();
    await page.getByText(/Recovery status: Awaiting verification/).waitFor();
    await page.setViewportSize({ width: 390, height: 844 });
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
    await page.setViewportSize({ width: 1440, height: 930 });
    await page.screenshot({ path: path.join(artifacts, 'portal-users-en-desktop.png'), fullPage: true });

    await maintainerTools.getByRole('link', { name: 'User activity' }).click();
    await page.getByRole('heading', { name: 'User activity', exact: true }).waitFor();
    await page.getByRole('combobox', { name: 'Service', exact: true }).click();
    await page.getByRole('option', { name: 'Accelerated downloads' }).click();
    await page.getByLabel('Days to add').fill('3');
    await page.getByRole('button', { name: 'Review grant' }).click();
    const confirmGrant = page.getByRole('alertdialog', { name: 'Confirm grant for all users' });
    await confirmGrant.getByText(/3 days of Accelerated downloads to every currently registered account/).waitFor();
    await confirmGrant.getByRole('button', { name: 'Cancel' }).click();
    assert.equal(bulkRequests.length, 0);
    await page.route(local + bulkGrant, async (route) => {
      // Commit the grant in the fixture and drop its response before the browser receives it.
      const committed = await route.fetch();
      assert.equal(committed.ok(), true);
      await route.abort();
    }, { times: 1 });
    await page.getByRole('button', { name: 'Review grant' }).click();
    await confirmGrant.getByRole('button', { name: 'Grant to all users' }).click();
    await page.getByRole('main').getByText('Could not reach the server. Check your connection and try again.').waitFor();
    assert.equal(bulkRequests.length, 1);
    await page.getByText('Your recent grants', { exact: true }).waitFor();

    await page.context().addCookies([{ name: 'fixture', value: 'admin2', url: local }]);
    const otherHistory = page.waitForResponse((response) => response.url() === local + bulkGrant && response.request().method() === 'GET');
    await page.reload();
    assert.deepEqual(await (await otherHistory).json(), []);
    await page.getByRole('button', { name: 'Review grant' }).waitFor();
    assert.equal(await page.getByRole('button', { name: 'Retry this grant' }).count(), 0);

    await page.context().addCookies([{ name: 'fixture', value: 'admin', url: local }]);
    await page.reload();
    await page.getByRole('button', { name: 'Retry this grant' }).click();
    await page.getByRole('main').getByText('Granted service time to 2 accounts.').waitFor();
    assert.equal(bulkRequests.length, 2);
    assert.equal(bulkRequests[0], bulkRequests[1]);
    assert.ok(userRows.every((user) => user.cdnExpireAt === 1796550000 + 3 * 86400));

    // A fresh browser session can recover the server receipt without pending browser state.
    const receiptPage = await browser.newPage({ locale: 'en-US' });
    await receiptPage.context().addCookies([{ name: 'fixture', value: 'admin', url: local }]);
    await receiptPage.goto(local + '/account/maintenance/user-activity/');
    await receiptPage.getByText('Your recent grants', { exact: true }).waitFor();
    await receiptPage.getByRole('row').filter({ hasText: 'Accelerated downloads' }).getByRole('cell', { name: '2', exact: true }).waitFor();
    assert.equal(await receiptPage.getByRole('button', { name: 'Retry this grant' }).count(), 0);
    await receiptPage.close();

    const recipient = await browser.newPage({ locale: 'en-US' });
    recipient.on('pageerror', (error) => errors.push(error.message));
    await recipient.goto(local + '/email-recovery/#' + recoveryCode);
    await recipient.waitForURL((url) => url.hash === '');
    await recipient.getByRole('button', { name: 'Confirm email change' }).click();
    await recipient.getByText('Your sign-in email has changed. You can sign in with the new address.').waitFor();
    await recipient.close();

    await page.getByRole('link', { name: 'System settings' }).click();
    await page.getByRole('heading', { name: 'Turnstile verification' }).waitFor();
    assert.equal(await page.getByLabel('Secret Key', { exact: true }).inputValue(), '');
    await page.getByLabel('Allow GitHub to create new Passports on the web').click();
    await page.getByRole('button', { name: 'Save GitHub settings' }).click();
    await page.getByText('GitHub settings saved.').waitFor();
    assert.equal(githubSettings.enabled, true);
    await page.getByLabel('Allow Discord to create new Passports on the web').click();
    await page.getByRole('button', { name: 'Save Discord settings' }).click();
    await page.getByText('Discord settings saved.').waitFor();
    assert.equal(discordSettings.enabled, true);
    await page.getByLabel('Public Site Key').fill('changed-public-key');
    await page.getByLabel('Secret Key', { exact: true }).fill('fixture-new-secret');
    await page.getByLabel('Allowed hostnames').fill('new.example.com');
    await page.getByRole('switch', { name: 'Require Turnstile verification' }).click();
    await page.locator('form').filter({ has: page.locator('#turnstile-enabled') }).getByRole('button', { name: 'Save settings' }).click();
    await page.getByText('Turnstile settings saved.').waitFor();
    assert.equal(await page.getByLabel('Secret Key', { exact: true }).inputValue(), '');
    await page.screenshot({ path: path.join(artifacts, 'portal-turnstile-en-desktop.png'), fullPage: true });
    await page.getByRole('link', { name: 'Developer', exact: true }).click();
    await fillLicenseApplication(page);
    await page.getByRole('button', { name: 'Submit application' }).click();
    await page.getByRole('region', { name: 'Notifications' }).getByRole('status').getByText('Developer license application submitted.').waitFor();
    assert.equal(licenseSubmitted, 2);

    await page.getByRole('button', { name: 'Sign out' }).click();
    await page.waitForURL((url) => url.pathname === '/');
    await page.goto(local + '/index.html');
    await page.waitForURL((url) => url.pathname === '/' && url.searchParams.has('returnTo'));
    await page.getByLabel('Email', { exact: true }).fill('fixture@example.com');
    await page.getByLabel('Password', { exact: true }).fill('fixture-password');
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await page.waitForURL('**/account/developer-license/');

    const mobile = await browser.newPage({ locale: 'en-US', viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, deviceScaleFactor: 1, reducedMotion: 'reduce' });
    mobile.on('pageerror', (error) => errors.push(error.message));
    await mobile.goto(local + '/');
    await mobile.getByRole('button', { name: 'Toggle color theme' }).click();
    assert.match(await mobile.locator('html').getAttribute('class'), /dark/);
    assert.equal(await mobile.evaluate(() => document.documentElement.classList.contains('theme-view-transition')), false);
    assert.equal(await mobile.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
    await mobile.reload();
    assert.match(await mobile.locator('html').getAttribute('class'), /dark/);
    await captureGuestHome(mobile, 'portal-home-en-mobile-dark.png');
    await mobile.getByRole('button', { name: 'Forgot password?' }).tap();
    await mobile.getByRole('heading', { name: 'Reset password', exact: true }).waitFor();
    assert.equal(await mobile.locator('.login-flip-track').evaluate((track) => getComputedStyle(track).transitionProperty), 'none');
    assert.equal(await mobile.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
    await mobile.screenshot({ path: path.join(artifacts, 'portal-password-reset-en-mobile-dark.png'), fullPage: true });
    await mobile.getByRole('button', { name: 'Back to sign in', exact: true }).tap();
    await mobile.getByRole('button', { name: 'Forgot password?' }).waitFor();
    assert.deepEqual(errors, []);
    console.log('Portal Playwright checks passed.');
  } finally {
    try {
      await browser?.close();
    } finally {
      await new Promise((resolve, reject) => server.close((error) => error ? reject(error) : resolve()));
      await new Promise((resolve, reject) => callback.close((error) => error ? reject(error) : resolve()));
    }
  }
}
main().catch((error) => { console.error(error); process.exitCode = 1; });
