/* Copyright (c) DGP Studio. All rights reserved. Licensed under the MIT license. */
'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const http = require('node:http');
const path = require('node:path');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../../Snap.Hutao.Server/wwwroot');
const pages = [
    { file: 'index.html', endpoint: '/Accession/ApplyOpenSourceLicense', action: 'license_application', field: 'projectUrlInput', value: 'https://example.com/project' },
    { file: 'redeem.html', endpoint: '/Redeem/Use', action: 'redeem', field: 'codeInput', value: 'AAAE8424-A614-49A1' }
];
const sdk = `
window.__widgets = [];
window.turnstile = {
    render(container, options) {
        window.__widgets.push(options);
        container.textContent = 'Turnstile (test fixture)';
        setTimeout(() => options.callback('synthetic-token-' + window.__widgets.length), 0);
        return window.__widgets.length - 1;
    },
    remove() { document.getElementById('turnstile-widget').textContent = ''; }
};
window.hutaoTurnstileReady();`;

async function until(check) {
    for (let i = 0; i < 100; i++) {
        if (await check()) return;
        await new Promise(resolve => setTimeout(resolve, 25));
    }
    throw new Error('Expected form state did not arrive');
}

async function fixture(browser, baseUrl, definition, options = {}) {
    const context = await browser.newContext({ viewport: { width: options.mobile ? 375 : 1280, height: 900 } });
    const page = await context.newPage();
    const requests = [];
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.clock.install();
    // These cases test the real form script, not Bootstrap layout or the external CAPTCHA service.
    await context.route('https://cdn.staticfile.org/**', route => route.fulfill({ contentType: 'text/css', body: '' }));
    await context.route('https://challenges.cloudflare.com/turnstile/v0/api.js**', route => options.scriptFailure
        ? route.abort('failed')
        : route.fulfill({ contentType: 'application/javascript', body: options.slowSdk ? 'window.turnstile = {};' : sdk }));
    await context.route('**/Turnstile/Config', async route => {
        if (options.slowConfig) await new Promise(resolve => setTimeout(resolve, 100));
        await route.fulfill({ contentType: 'application/json', body: JSON.stringify({ retcode: 0, data: { Enabled: !options.disabled, SiteKey: options.disabled ? null : 'synthetic-site-key' } }) });
    });
    await context.route(`**${definition.endpoint}`, async route => {
        requests.push(route.request().postDataJSON());
        if (options.networkFailure) return route.abort('failed');
        await new Promise(resolve => setTimeout(resolve, 100));
        await route.fulfill({ contentType: 'application/json', body: JSON.stringify(options.error
            ? { retcode: 515001, message: '人机验证失败，请重新完成验证' }
            : { retcode: 0, message: '提交成功' }) });
    });
    await page.goto(`${baseUrl}/${definition.file}`);
    await page.clock.runFor(20);
    const button = page.locator('button[type="submit"]');
    if (!options.disabled && !options.slowSdk && !options.scriptFailure) await until(() => button.isEnabled());
    return { context, page, button, requests, errors };
}

async function fill(page, definition) {
    await page.locator('#userNameInput').fill('owner@example.com');
    await page.locator(`#${definition.field}`).fill(definition.value);
}

async function run() {
    const allowed = new Set(['index.html', 'redeem.html', 'js/turnstile-form.js', 'favicon.ico']);
    const server = http.createServer(async (request, response) => {
        const file = new URL(request.url, 'http://localhost').pathname.slice(1);
        if (!allowed.has(file)) return response.writeHead(404).end();
        try {
            const type = file.endsWith('.js') ? 'application/javascript' : file.endsWith('.ico') ? 'image/x-icon' : 'text/html';
            response.writeHead(200, { 'content-type': type }).end(await fs.readFile(path.join(root, file)));
        } catch { response.writeHead(404).end(); }
    });
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const baseUrl = `http://127.0.0.1:${server.address().port}`;
    const browser = await chromium.launch();
    let passed = 0;
    async function test(name, action) {
        await action();
        passed++;
        console.log(`PASS ${name}`);
    }
    try {
        for (const definition of pages) {
            for (const mobile of [false, true]) {
                await test(`${definition.file} ${mobile ? 'mobile' : 'desktop'}: verified submission and repeated-click guard`, async () => {
                    const { context, page, button, requests, errors } = await fixture(browser, baseUrl, definition, { mobile });
                    await fill(page, definition);
                    assert.equal(await page.evaluate(() => window.__widgets[0].action), definition.action);
                    await button.dblclick();
                    await until(async () => (await page.locator('#turnstile-status').textContent()) === '提交成功');
                    await page.clock.runFor(20);
                    await until(() => button.isEnabled());
                    assert.equal(requests.length, 1);
                    assert.equal(requests[0].Token, 'synthetic-token-1');
                    assert.equal(requests[0][definition.file === 'index.html' ? 'UserName' : 'username'], 'owner@example.com');
                    assert.equal(requests[0][definition.file === 'index.html' ? 'ProjectUrl' : 'code'], definition.value);
                    if (definition.file === 'redeem.html') assert.equal(await page.locator('#codeInput').inputValue(), '');
                    assert.equal(await page.evaluate(() => window.__widgets.length), 2);
                    assert.deepEqual(errors, []);
                    await context.close();
                });
            }
            for (const slowSdk of [false, true]) {
                await test(`${definition.file}: ${slowSdk ? 'configuration before SDK' : 'SDK before configuration'}`, async () => {
                    const { context, page, button, errors } = await fixture(browser, baseUrl, definition, { slowSdk, slowConfig: !slowSdk });
                    if (slowSdk) {
                        assert.equal(await button.isDisabled(), true);
                        await page.clock.fastForward(15000);
                        assert.match(await page.locator('#turnstile-status').textContent(), /未能加载/);
                        await page.evaluate(sdk);
                        await page.clock.runFor(20);
                    }
                    await until(() => button.isEnabled());
                    assert.equal(await page.evaluate(() => window.__widgets.length), 1);
                    assert.deepEqual(errors, []);
                    await context.close();
                });
            }
            for (const networkFailure of [false, true]) {
                await test(`${definition.file}: ${networkFailure ? 'network' : 'verification'} failure refreshes challenge for retry`, async () => {
                    const { context, page, button, requests, errors } = await fixture(browser, baseUrl, definition, { error: !networkFailure, networkFailure });
                    await fill(page, definition);
                    await button.click();
                    await until(async () => /人机验证失败|服务连接失败/.test(await page.locator('#turnstile-status').textContent()));
                    await page.clock.runFor(20);
                    await until(() => button.isEnabled());
                    assert.equal(await page.locator(`#${definition.field}`).inputValue(), definition.value);
                    await button.click();
                    await until(() => requests.length === 2);
                    assert.notEqual(requests[0].Token, requests[1].Token);
                    assert.deepEqual(errors, []);
                    await context.close();
                });
            }
            await test(`${definition.file}: missing configuration disables submission`, async () => {
                const { context, page, button, requests } = await fixture(browser, baseUrl, definition, { disabled: true });
                assert.match(await page.locator('#turnstile-status').textContent(), /暂未配置/);
                assert.equal(await button.isDisabled(), true);
                assert.equal(requests.length, 0);
                await context.close();
            });
            await test(`${definition.file}: script failure remains readable`, async () => {
                const { context, page, button, errors } = await fixture(browser, baseUrl, definition, { scriptFailure: true, slowConfig: true });
                assert.match(await page.locator('#turnstile-status').textContent(), /脚本加载失败/);
                assert.equal(await button.isDisabled(), true);
                assert.deepEqual(errors, []);
                await context.close();
            });
        }
        console.log(`${passed} Turnstile form scenarios passed.`);
    } finally {
        await browser.close();
        await new Promise(resolve => server.close(resolve));
    }
}
run().catch(error => { console.error(error); process.exitCode = 1; });
