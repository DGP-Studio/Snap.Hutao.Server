/* Copyright (c) DGP Studio. All rights reserved. Licensed under the MIT license. */
'use strict';
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require('playwright');

async function run() {
    const origin = 'http://127.0.0.1';
    const api = '/admin/user-agent/api';
    const root = path.resolve(__dirname, '../../Snap.Hutao.Server/wwwroot');
    const files = new Map([
        ['/admin/user-agent.html', 'text/html; charset=utf-8'],
        ['/css/user-agent-admin.css', 'text/css; charset=utf-8'],
        ['/js/user-agent-admin.js', 'application/javascript; charset=utf-8'],
        ['/favicon.ico', 'image/x-icon'],
    ]);
    const reviewedRevision = '00000000-0000-0000-0000-000000000001';
    const currentRevision = '00000000-0000-0000-0000-000000000002';
    const conflict = '策略已更新，请核对当前规则后重新确认开关。';
    const deleteConflict = '策略已更新，请核对当前规则后重新确认删除。';
    const backup = 'GET /GachaLog/Entries';
    const statistics = 'GET /GachaLog/Statistics/CurrentEventStatistics';
    let policy = {
        enabled: false,
        revision: reviewedRevision,
        rules: [{ Id: 'rule', ClientName: 'Snap Hutao', Mode: 'Any' }],
        endpoints: [{ id: backup, enabled: true }, { id: statistics, enabled: false }],
    };
    const writes = [];
    const deletes = [];
    const browser = await chromium.launch();
    try {
        const page = await browser.newPage();
        await page.route(`${origin}/**`, async route => {
            const request = route.request();
            const address = new URL(request.url());
            const url = address.pathname;
            if (files.has(url)) {
                return route.fulfill({ path: path.join(root, url.slice(1)), contentType: files.get(url) });
            }
            if (url === api) return route.fulfill({ json: policy });
            if (url === `${api}/antiforgery`) return route.fulfill({ json: { token: 'fixture-form-token' } });
            if ([`${api}/settings`, `${api}/endpoints`].includes(url) && request.method() === 'PUT') {
                const write = request.postDataJSON();
                writes.push(write);
                if (write.Revision !== policy.revision) return route.fulfill({ status: 409, json: { message: conflict } });
                if (url === `${api}/settings`) policy.enabled = write.Enabled;
                else policy.endpoints.find(endpoint => endpoint.id === write.EndpointId).enabled = write.Enabled;
                policy.revision = `00000000-0000-0000-0000-00000000000${writes.length + 1}`;
                return route.fulfill({ status: 204 });
            }
            if (url === `${api}/rules/rule` && request.method() === 'DELETE') {
                const revision = address.searchParams.get('revision');
                deletes.push(revision);
                if (revision !== policy.revision) return route.fulfill({ status: 409, json: { message: deleteConflict } });
                policy.rules = [];
                return route.fulfill({ status: 204 });
            }
            return route.fulfill({ status: 404 });
        });
        await page.goto(`${origin}/admin/user-agent.html`);
        await page.getByRole('cell', { name: 'Snap Hutao', exact: true }).waitFor();
        policy = { ...policy, enabled: false, revision: currentRevision, rules: [] };
        await page.getByRole('button', { name: '开启校验' }).click();
        await page.getByText(conflict, { exact: true }).waitFor();
        await page.getByText('暂无允许规则。', { exact: true }).waitFor();
        assert.deepEqual(writes, [{ Enabled: true, Revision: reviewedRevision }]);
        assert.equal(policy.enabled, false);

        const confirmation = page.waitForEvent('dialog').then(async dialog => {
            const message = dialog.message();
            await dialog.accept();
            return message;
        });
        await page.getByRole('button', { name: '开启校验' }).click();
        assert.match(await confirmation, /允许名单为空/);
        await page.getByRole('button', { name: '关闭校验' }).waitFor();
        assert.deepEqual(writes, [
            { Enabled: true, Revision: reviewedRevision },
            { Enabled: true, Revision: currentRevision },
        ]);
        console.log('PASS user-agent admin refreshes a stale rule list and requires fresh confirmation');

        const backupSwitch = page.getByRole('switch', { name: backup });
        const statisticsSwitch = page.getByRole('switch', { name: statistics });
        await page.getByRole('searchbox', { name: '搜索接口' }).fill('/Entries');
        assert.equal(await statisticsSwitch.count(), 0);
        await backupSwitch.click();
        await page.getByRole('switch', { name: backup, checked: false }).waitFor();
        assert.deepEqual(writes[2], { EndpointId: backup, Enabled: false, Revision: '00000000-0000-0000-0000-000000000003' });
        await page.getByRole('searchbox', { name: '搜索接口' }).clear();
        assert.equal(await statisticsSwitch.getAttribute('aria-checked'), 'false');
        assert.equal(policy.enabled, true);
        console.log('PASS user-agent admin filters routes and updates one endpoint at a time');

        const official = { Id: 'rule', ClientName: 'Snap Hutao', Mode: 'Any' };
        policy = { enabled: true, revision: reviewedRevision, rules: [official, { Id: 'other', ClientName: 'OtherClient', Mode: 'Any' }], endpoints: [{ id: backup, enabled: true }] };
        await page.reload();
        await page.getByRole('cell', { name: 'OtherClient', exact: true }).waitFor();
        policy = { ...policy, revision: currentRevision, rules: [official] };
        const deleteRule = page.getByRole('button', { name: '删除 Snap Hutao', exact: true });
        const acceptDelete = async () => {
            const prompt = page.waitForEvent('dialog').then(async dialog => {
                const message = dialog.message();
                await dialog.accept();
                return message;
            });
            await deleteRule.click();
            return prompt;
        };
        assert.match(await acceptDelete(), /删除 Snap Hutao/);
        await page.getByText(deleteConflict, { exact: true }).waitFor();
        assert.deepEqual(deletes, [reviewedRevision]);
        assert.equal(policy.rules.length, 1);
        assert.match(await acceptDelete(), /删除最后一条规则/);
        await page.getByText('已删除规则。', { exact: true }).waitFor();
        assert.deepEqual(deletes, [reviewedRevision, currentRevision]);
        console.log('PASS user-agent admin requires a new confirmation to delete the last rule');
    } finally {
        await browser.close();
    }
}

run().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
