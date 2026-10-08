/* Copyright (c) DGP Studio. All rights reserved. Licensed under the MIT license. */
'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const http = require('node:http');
const path = require('node:path');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../../Snap.Hutao.Server/wwwroot');
const output = path.resolve(__dirname, '../../../../output/playwright');
const token = 'a'.repeat(64);
const requestId = 'b'.repeat(64);
const entries = [{ Uid: '100000001', ItemCount: 2 }, { Uid: '100000002', ItemCount: 1 }];
const exportFile = { info: { version: 'v4.1' }, hk4e: entries.map(entry => ({ uid: entry.Uid, timezone: 0, list: [] })) };
const widgetScript = `
window.__exportWidgets = [];
window.turnstile = {
    render(selector, options) {
        const id = window.__exportWidgets.length;
        window.__exportWidgets.push(options);
        document.querySelector(selector).textContent = '人机验证（本地测试）';
        setTimeout(() => options.callback('synthetic-turnstile-token'), 0);
        return id;
    },
    remove() { document.querySelector('#turnstile-widget').textContent = ''; }
};
window.gachaTurnstileReady();`;

async function until(check) {
    for (let attempt = 0; attempt < 100; attempt++) {
        if (await check()) return;
        await new Promise(resolve => setTimeout(resolve, 25));
    }
    throw new Error('Expected browser state did not arrive');
}

async function fixture(browser, baseUrl, viewport, overrides = {}) {
    const context = await browser.newContext({ viewport, acceptDownloads: true });
    const page = await context.newPage();
    const calls = [];
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.clock.install();
    await context.route('https://challenges.cloudflare.com/turnstile/v0/api.js**', route => overrides.WidgetScript === null
        ? route.abort('failed')
        : route.fulfill({ contentType: 'application/javascript', body: overrides.WidgetScript ?? widgetScript }));
    await context.route('**/GachaLog/WebExport/*', async route => {
        const action = new URL(route.request().url()).pathname.split('/').pop();
        const body = route.request().postDataJSON();
        calls.push({ action, body, header: route.request().headers()['x-gacha-export-token'] });
        if (overrides[action]) return overrides[action](route, body);
        const values = {
            Config: { Enabled: true, SiteKey: 'synthetic-site-key' },
            SendCode: { RequestId: requestId, RetryAfter: 60 },
            VerifyCode: { Token: token, ExpiresAt: Math.floor(Date.now() / 1000) + 900 },
            Entries: entries,
            Logout: null,
        };
        if (action === 'Download') return route.fulfill({ contentType: 'application/json', headers: { 'content-disposition': 'attachment; filename="SnapHutao-UIGF-test.json"' }, body: JSON.stringify(exportFile) });
        return route.fulfill({ contentType: 'application/json', body: JSON.stringify({ retcode: 0, data: values[action] }) });
    });
    await page.goto(`${baseUrl}/gacha-export.html`);
    assert.equal(await page.locator('.brand img').getAttribute('src'), '/favicon.ico');
    // Playwright aborts every routed URL ending in /favicon.ico, including normal img requests.
    // Keep the production reference intact and load the same asset with a query in this fixture.
    await page.locator('.brand img').evaluate(async image => { image.src += '?browser-test'; await image.decode(); });
    await page.clock.runFor(20);
    await until(() => page.locator('#email').isEnabled());
    if (overrides.BeforeWidgetReady) await overrides.BeforeWidgetReady(page, calls, errors);
    await page.clock.runFor(20);
    if (overrides.WaitForWidget !== false) await until(() => page.locator('#send').isEnabled());
    return { context, page, calls, errors };
}

async function send(page) {
    await page.locator('#email').fill('owner@example.com');
    await page.locator('#send').click();
    await until(() => page.locator('#verify-form').isVisible());
}

async function verify(page) {
    await send(page);
    await page.locator('#code').fill('123456');
    await page.locator('#verify').click();
    await until(async () => await page.locator('#entries input').count() === 2);
}

async function run() {
    const files = {
        '/gacha-export.html': ['gacha-export.html', 'text/html'],
        '/css/gacha-export.css': ['css/gacha-export.css', 'text/css'],
        '/js/gacha-export.js': ['js/gacha-export.js', 'application/javascript'],
        '/favicon.ico': ['favicon.ico', 'image/x-icon'],
        '/img/GachaLog.png': ['img/GachaLog.png', 'image/png'],
    };
    const server = http.createServer(async (request, response) => {
        const resource = files[new URL(request.url, 'http://localhost').pathname];
        if (!resource) { response.writeHead(404).end(); return; }
        try { response.writeHead(200, { 'content-type': resource[1] }).end(await fs.readFile(path.join(root, resource[0]))); }
        catch { response.writeHead(404).end(); }
    });
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const baseUrl = `http://127.0.0.1:${server.address().port}`;
    const browser = await chromium.launch();
    await fs.mkdir(output, { recursive: true });
    let passed = 0;
    async function test(name, action) {
        await action();
        passed++;
        console.log(`PASS ${name}`);
    }
    try {
        await test('configuration arrives before Turnstile SDK without mistaking a DOM element for the API', async () => {
            const { context, page, errors } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                WidgetScript: 'window.__turnstileScriptLoaded = true;',
                BeforeWidgetReady: async page => {
                    await until(() => page.evaluate(() => window.__turnstileScriptLoaded));
                    assert.equal(await page.locator('#send').isDisabled(), true);
                    assert.equal(await page.locator('#status').textContent(), '请输入邮箱并完成人机验证。');
                    await page.evaluate(widgetScript);
                }
            });
            assert.equal(await page.evaluate(() => window.__exportWidgets.length), 1);
            assert.deepEqual(errors, []);
            await send(page);
            await context.close();
        });
        await test('partially initialized SDK waits for onload and renders once', async () => {
            const { context, page, errors } = await fixture(browser, baseUrl, { width: 375, height: 812 }, {
                WidgetScript: 'window.turnstile = {};',
                BeforeWidgetReady: async page => {
                    assert.equal(await page.locator('#send').isDisabled(), true);
                    assert.equal(await page.locator('#status').textContent(), '请输入邮箱并完成人机验证。');
                    await page.evaluate(widgetScript);
                    await page.evaluate(() => { window.gachaTurnstileReady(); window.gachaTurnstileReady(); });
                }
            });
            assert.equal(await page.evaluate(() => window.__exportWidgets.length), 1);
            assert.deepEqual(errors, []);
            await context.close();
        });
        await test('SDK methods alone do not render before the official onload callback', async () => {
            const { context, page, errors } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                WidgetScript: widgetScript.replace('window.gachaTurnstileReady();', ''),
                BeforeWidgetReady: async page => {
                    assert.equal(await page.evaluate(() => window.__exportWidgets.length), 0);
                    assert.equal(await page.locator('#send').isDisabled(), true);
                    await page.evaluate(() => window.gachaTurnstileReady());
                }
            });
            assert.equal(await page.evaluate(() => window.__exportWidgets.length), 1);
            assert.deepEqual(errors, []);
            await context.close();
        });
        await test('slow SDK reports loading timeout and recovers without a page refresh', async () => {
            const { context, page, errors } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                WidgetScript: 'window.turnstile = {};', WaitForWidget: false
            });
            await page.clock.fastForward(15000);
            assert.match(await page.locator('#status').textContent(), /人机验证未能加载/);
            assert.equal(await page.locator('#send').isDisabled(), true);
            await page.evaluate(widgetScript);
            await page.clock.runFor(20);
            await until(() => page.locator('#send').isEnabled());
            assert.equal(await page.locator('#status').textContent(), '请输入邮箱并完成人机验证。');
            assert.deepEqual(errors, []);
            await context.close();
        });
        await test('script failure before configuration keeps a readable error and send disabled', async () => {
            const { context, page, errors } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                WidgetScript: null, WaitForWidget: false,
                Config: async route => {
                    await new Promise(resolve => setTimeout(resolve, 100));
                    await route.fulfill({ contentType: 'application/json', body: JSON.stringify({ retcode: 0, data: { Enabled: true, SiteKey: 'synthetic-site-key' } }) });
                }
            });
            assert.match(await page.locator('#status').textContent(), /人机验证脚本加载失败/);
            assert.equal(await page.locator('#send').isDisabled(), true);
            assert.deepEqual(errors, []);
            await context.close();
        });
        for (const [name, viewport] of Object.entries({ desktop: { width: 1280, height: 900 }, mobile: { width: 375, height: 812 }, narrowMobile: { width: 320, height: 812 } })) {
            await test(`${name}: verification, multi-selection, download and logout`, async () => {
                const { context, page, calls, errors } = await fixture(browser, baseUrl, viewport);
                await page.screenshot({ path: path.join(output, `${name}-email.png`), fullPage: true });
                assert.equal(await page.locator('.brand img').evaluate(image => image.complete && image.naturalWidth > 0), true);
                if (viewport.width === 320) assert.equal(await page.evaluate(() => window.__exportWidgets.at(-1).size), 'compact');
                await verify(page);
                assert.equal(await page.locator('#download').isDisabled(), true);
                await page.locator('#select-all').check();
                await until(() => page.locator('#download').isEnabled());
                await page.screenshot({ path: path.join(output, `${name}-entries.png`), fullPage: true });
                const downloaded = page.waitForEvent('download');
                await page.locator('#download').click();
                const download = await downloaded;
                assert.equal(download.suggestedFilename(), 'SnapHutao-UIGF-test.json');
                assert.deepEqual(JSON.parse(await fs.readFile(await download.path(), 'utf8')), exportFile);
                const request = calls.find(call => call.action === 'Download');
                assert.deepEqual(request.body.Uids, entries.map(entry => entry.Uid));
                assert.equal(request.header, token);
                assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
                assert.deepEqual(await page.evaluate(() => [localStorage.length, sessionStorage.length]), [0, 0]);
                await page.locator('#logout').click();
                await until(() => page.locator('#email').isEnabled());
                assert.equal(await page.locator('#entries input').count(), 0);
                assert.equal(await page.locator('#verified-email').textContent(), '');
                await until(() => calls.some(call => call.action === 'Logout'));
                assert.deepEqual(errors, []);
                await context.close();
            });
        }
        await test('resend countdown and repeated-click guard', async () => {
            const { context, page, calls } = await fixture(browser, baseUrl, { width: 1280, height: 900 });
            await send(page);
            assert.equal(await page.locator('#send').isDisabled(), true);
            await page.clock.fastForward(61000);
            await until(() => page.locator('#send').isEnabled());
            await page.locator('#send').dblclick();
            await until(() => calls.filter(call => call.action === 'SendCode').length === 2);
            assert.equal(calls.filter(call => call.action === 'SendCode').length, 2);
            await context.close();
        });
        await test('late callbacks from replaced Turnstile widget are ignored', async () => {
            const { context, page } = await fixture(browser, baseUrl, { width: 1280, height: 900 });
            await send(page);
            await page.clock.runFor(20);
            await page.evaluate(() => window.__exportWidgets[0]['expired-callback']());
            await page.clock.fastForward(61000);
            await until(() => page.locator('#send').isEnabled());
            await context.close();
        });
        await test('failed download displays error and keeps selection', async () => {
            const { context, page } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                Download: route => route.fulfill({ status: 403, contentType: 'application/json', body: JSON.stringify({ retcode: 511002, message: '记录已不存在，请刷新列表。' }) })
            });
            await verify(page);
            await page.locator('#select-all').check();
            await page.locator('#download').click();
            await until(async () => (await page.locator('#status').textContent()).includes('记录已不存在'));
            assert.equal(await page.locator('#entries input:checked').count(), 2);
            assert.equal(await page.locator('#download').isEnabled(), true);
            await context.close();
        });
        await test('empty account shows no selectable UID', async () => {
            const { context, page } = await fixture(browser, baseUrl, { width: 375, height: 812 }, {
                Entries: route => route.fulfill({ contentType: 'application/json', body: JSON.stringify({ retcode: 0, data: [] }) })
            });
            await send(page);
            await page.locator('#code').fill('123456');
            await page.locator('#verify').click();
            await until(async () => (await page.locator('#status').textContent()).includes('尚无云端'));
            assert.equal(await page.locator('#download').isDisabled(), true);
            await context.close();
        });
        await test('local expiry clears sensitive state', async () => {
            const { context, page } = await fixture(browser, baseUrl, { width: 1280, height: 900 });
            await verify(page);
            await page.clock.fastForward(901000);
            await until(() => page.locator('#email-stage').isVisible());
            assert.equal(await page.locator('#entries input').count(), 0);
            assert.equal(await page.locator('#verified-email').textContent(), '');
            await context.close();
        });
        await test('server expiry clears sensitive state on failed download', async () => {
            const { context, page } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                Download: route => route.fulfill({ status: 401, contentType: 'application/json', body: JSON.stringify({ retcode: 514002, message: '验证已失效。' }) })
            });
            await verify(page);
            await page.locator('#select-all').check();
            await page.locator('#download').click();
            await until(() => page.locator('#email-stage').isVisible());
            assert.equal(await page.locator('#entries input').count(), 0);
            assert.equal(await page.locator('#verified-email').textContent(), '');
            await context.close();
        });
        await test('switching email discards late verification and revokes its credential', async () => {
            let release;
            const gate = new Promise(resolve => { release = resolve; });
            let verifying = false;
            const { context, page, calls } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                VerifyCode: async route => {
                    verifying = true;
                    await gate;
                    await route.fulfill({ contentType: 'application/json', body: JSON.stringify({ retcode: 0, data: { Token: token, ExpiresAt: Math.floor(Date.now() / 1000) + 900 } }) });
                }
            });
            await send(page);
            await page.locator('#code').fill('123456');
            await page.locator('#verify').click();
            await until(() => verifying);
            await page.locator('#change-email').click();
            await page.locator('#email').fill('next@example.com');
            release();
            await until(() => calls.some(call => call.action === 'Logout'));
            assert.equal(await page.locator('#email').inputValue(), 'next@example.com');
            assert.equal(await page.locator('#entries-stage').isHidden(), true);
            assert.equal(calls.filter(call => call.action === 'Entries').length, 0);
            await context.close();
        });
        await test('switching email discards late UID list', async () => {
            let release;
            const gate = new Promise(resolve => { release = resolve; });
            let listing = false;
            const { context, page } = await fixture(browser, baseUrl, { width: 1280, height: 900 }, {
                Entries: async route => {
                    listing = true;
                    await gate;
                    await route.fulfill({ contentType: 'application/json', body: JSON.stringify({ retcode: 0, data: entries }) });
                }
            });
            await send(page);
            await page.locator('#code').fill('123456');
            await page.locator('#verify').click();
            await until(() => listing);
            await page.locator('#logout').click();
            release();
            await until(() => page.locator('#email').isEnabled());
            await page.waitForTimeout(100);
            assert.equal(await page.locator('#entries input').count(), 0);
            assert.equal(await page.locator('#entries-stage').isHidden(), true);
            await context.close();
        });
        console.log(`${passed} browser scenarios passed. Screenshots: ${output}`);
    } finally {
        await browser.close();
        await new Promise(resolve => server.close(resolve));
    }
}
run().catch(error => { console.error(error); process.exitCode = 1; });
