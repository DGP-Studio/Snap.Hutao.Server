/* Copyright (c) DGP Studio. All rights reserved. Licensed under the MIT license. */
(() => {
    'use strict';
    const base = '/GachaLog/WebExport';
    const byId = id => document.getElementById(id);
    const ui = Object.fromEntries(['status', 'email', 'code', 'send', 'verify', 'send-form', 'verify-form', 'email-stage', 'entries-stage', 'entries', 'select-all', 'selection', 'download', 'refresh', 'verified-email'].map(id => [id, byId(id)]));
    let generation = 0;
    let available = false;
    let siteKey = '';
    let widget = null;
    let widgetRevision = 0;
    let turnstileReady = false;
    let turnstileLoadFailed = false;
    let turnstileToken = '';
    let requestId = '';
    let token = '';
    let expiresAt = 0;
    let resendAt = 0;
    let busy = false;

    function message(text, error = false) {
        ui.status.textContent = text;
        ui.status.classList.toggle('error', error);
    }

    function updateControls() {
        const seconds = Math.max(0, Math.ceil((resendAt - Date.now()) / 1000));
        ui.send.disabled = !available || busy || !turnstileToken || seconds > 0;
        ui.send.textContent = seconds > 0 ? `${seconds} 秒后可重发` : requestId ? '重新发送验证码' : '发送验证码';
        ui.verify.disabled = busy || !requestId;
        ui.refresh.disabled = busy;
        const checkboxes = [...ui.entries.querySelectorAll('input')];
        const selected = checkboxes.filter(input => input.checked).length;
        ui.download.disabled = busy || !token || selected === 0;
        ui.download.textContent = busy && token ? '正在处理…' : '下载 UIGF 文件';
        ui['select-all'].disabled = busy || checkboxes.length === 0;
        ui['select-all'].checked = checkboxes.length > 0 && selected === checkboxes.length;
        ui['select-all'].indeterminate = selected > 0 && selected < checkboxes.length;
        checkboxes.forEach(input => { input.disabled = busy; });
        ui.selection.textContent = selected > 0 ? `已选择 ${selected} 个 UID，将合并为一个 UIGF v4.1 文件` : '尚未选择 UID';
    }

    function renderTurnstile() {
        if (!turnstileReady || typeof window.turnstile?.render !== 'function' || !available || token) return;
        const container = byId('turnstile-widget');
        if (!container) {
            widget = null;
            turnstileToken = '';
            message('人机验证组件未加载，请刷新页面后重试。', true);
            updateControls();
            return;
        }
        if (widget !== null) window.turnstile.remove(widget);
        turnstileToken = '';
        const current = generation;
        const revision = ++widgetRevision;
        widget = window.turnstile.render('#turnstile-widget', {
            sitekey: siteKey, action: 'gacha_export', size: container.clientWidth < 300 ? 'compact' : 'flexible', appearance: 'interaction-only', language: 'zh-CN',
            callback: value => {
                if (current !== generation || revision !== widgetRevision || token) return;
                turnstileToken = value;
                updateControls();
            },
            'expired-callback': () => {
                if (current !== generation || revision !== widgetRevision || token) return;
                turnstileToken = '';
                updateControls();
            },
            'error-callback': () => {
                if (current !== generation || revision !== widgetRevision || token) return;
                turnstileToken = '';
                message('人机验证暂时不可用，请检查网络后刷新页面。', true);
                updateControls();
            }
        });
        updateControls();
    }
    window.gachaTurnstileReady = () => {
        turnstileReady = typeof window.turnstile?.render === 'function' && typeof window.turnstile?.remove === 'function';
        if (turnstileReady) turnstileLoadFailed = false;
        if (turnstileReady && available && !requestId && !token) message('请输入邮箱并完成人机验证。');
        if (widget === null) renderTurnstile();
    };
    byId('turnstile-script').addEventListener('error', () => {
        turnstileLoadFailed = true;
        if (available) message('人机验证脚本加载失败，请检查网络后刷新页面。', true);
    });
    setTimeout(() => {
        if (available && !turnstileReady) message('人机验证未能加载，请检查网络后刷新页面。', true);
    }, 15000);

    function revoke(value) {
        if (!value) return;
        fetch(`${base}/Logout`, { method: 'POST', headers: { 'X-Gacha-Export-Token': value }, cache: 'no-store', keepalive: true }).catch(() => {});
    }

    function clearSession(text = '请输入邮箱并完成人机验证。') {
        const previous = token;
        generation++;
        token = '';
        expiresAt = 0;
        requestId = '';
        resendAt = 0;
        busy = false;
        ui.code.value = '';
        ui.email.value = '';
        ui.email.disabled = !available;
        ui.entries.replaceChildren();
        ui['verified-email'].textContent = '';
        ui['verify-form'].hidden = true;
        ui['entries-stage'].hidden = true;
        ui['email-stage'].hidden = false;
        message(text);
        renderTurnstile();
        updateControls();
        revoke(previous);
    }

    async function api(path, body, current, credential = token) {
        const headers = {};
        if (body !== undefined) headers['Content-Type'] = 'application/json';
        if (credential) headers['X-Gacha-Export-Token'] = credential;
        const response = await fetch(`${base}/${path}`, { method: body === undefined ? 'GET' : 'POST', headers, body: body === undefined ? undefined : JSON.stringify(body), cache: 'no-store' });
        if (path === 'Download' && response.ok && response.headers.get('content-type')?.includes('application/json')) {
            const blob = await response.blob();
            return current === generation ? { blob, disposition: response.headers.get('content-disposition') } : null;
        }
        const result = await response.json().catch(() => ({ message: '服务暂时不可用，请稍后重试。' }));
        if (current !== generation) {
            if (path === 'VerifyCode') revoke(result.data?.Token);
            return null;
        }
        if (!response.ok || result.retcode !== 0) {
            if (response.status === 401) {
                clearSession('验证已过期，请重新验证邮箱。');
                return null;
            }
            if (path === 'SendCode' && response.status === 429) {
                resendAt = Date.now() + (Number(response.headers.get('retry-after')) || 60) * 1000;
            }
            throw new Error(result.message || result.title || '请求失败，请稍后重试。');
        }
        return result.data;
    }

    async function perform(action) {
        if (busy) return;
        const current = generation;
        busy = true;
        updateControls();
        try { await action(current); }
        catch (error) { if (current === generation) message(error.message || '网络连接失败，请稍后重试。', true); }
        finally {
            if (current === generation) { busy = false; updateControls(); }
        }
    }

    async function loadEntries(current) {
        ui.entries.replaceChildren();
        const entries = await api('Entries', undefined, current);
        if (!entries || current !== generation) return;
        for (const entry of entries) {
            const label = document.createElement('label');
            label.className = 'entry';
            const checkbox = document.createElement('input');
            checkbox.type = 'checkbox';
            checkbox.value = entry.Uid;
            checkbox.addEventListener('change', updateControls);
            const uid = document.createElement('span');
            uid.textContent = entry.Uid;
            const count = document.createElement('small');
            count.textContent = `${entry.ItemCount} 条记录`;
            label.append(checkbox, uid, count);
            ui.entries.append(label);
        }
        message(entries.length ? '请选择需要导出的 UID。' : '此账号尚无云端祈愿记录。仅可导出已上传到胡桃云的数据。');
    }

    ui['send-form'].addEventListener('submit', event => {
        event.preventDefault();
        if (!turnstileToken || Date.now() < resendAt || !available) return;
        perform(async current => {
            const email = ui.email.value.trim();
            ui.email.value = email;
            ui.email.disabled = true;
            try {
                const data = await api('SendCode', { Email: email, TurnstileToken: turnstileToken }, current, '');
                if (!data) return;
                requestId = data.RequestId;
                resendAt = Date.now() + data.RetryAfter * 1000;
                ui.code.value = '';
                ui['verify-form'].hidden = false;
                message('若此邮箱已注册，验证码将发送至邮箱。请检查收件箱及垃圾邮件。');
                ui.code.focus();
            } finally {
                if (current === generation) {
                    ui.email.disabled = !!requestId;
                    renderTurnstile();
                }
            }
        });
    });

    ui['verify-form'].addEventListener('submit', event => {
        event.preventDefault();
        if (!requestId) return;
        perform(async current => {
            const data = await api('VerifyCode', { RequestId: requestId, Code: ui.code.value.trim() }, current, '');
            if (!data) return;
            token = data.Token;
            expiresAt = data.ExpiresAt * 1000;
            ui.code.value = '';
            requestId = '';
            turnstileToken = '';
            widgetRevision++;
            if (widget !== null && window.turnstile) { window.turnstile.remove(widget); widget = null; }
            ui['email-stage'].hidden = true;
            ui['entries-stage'].hidden = false;
            ui['verified-email'].textContent = ui.email.value;
            await loadEntries(current);
        });
    });

    byId('change-email').addEventListener('click', () => clearSession());
    byId('logout').addEventListener('click', () => clearSession());
    ui.refresh.addEventListener('click', () => perform(loadEntries));
    ui['select-all'].addEventListener('change', () => {
        ui.entries.querySelectorAll('input').forEach(input => { input.checked = ui['select-all'].checked; });
        updateControls();
    });
    ui.download.addEventListener('click', () => perform(async current => {
        const uids = [...ui.entries.querySelectorAll('input:checked')].map(input => input.value);
        if (!uids.length) return;
        const result = await api('Download', { Uids: uids }, current);
        if (!result) return;
        const url = URL.createObjectURL(result.blob);
        const link = document.createElement('a');
        link.href = url;
        const filename = result.disposition?.match(/filename="?([^";]+)"?/i)?.[1];
        link.download = filename || `SnapHutao-UIGF-${Date.now()}.json`;
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        message('下载已开始，所选 UID 已合并为一个 UIGF v4.1 文件。');
    }));

    setInterval(() => {
        if (token && Date.now() >= expiresAt) clearSession('验证已过期，请重新验证邮箱。');
        updateControls();
    }, 1000);
    perform(async current => {
        const config = await api('Config', undefined, current, '');
        if (!config) return;
        available = config.Enabled;
        siteKey = config.SiteKey || '';
        ui.email.disabled = !available;
        message(available ? '请输入邮箱并完成人机验证。' : '网页导出服务暂未开放，请稍后再来。');
        if (available && turnstileLoadFailed) message('人机验证脚本加载失败，请检查网络后刷新页面。', true);
        renderTurnstile();
    });
})();
