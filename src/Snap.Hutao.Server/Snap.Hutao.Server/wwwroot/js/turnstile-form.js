/* Copyright (c) DGP Studio. All rights reserved. Licensed under the MIT license. */
(() => {
    'use strict';
    const form = document.getElementById('turnstile-form');
    const button = form.querySelector('button[type="submit"]');
    const status = document.getElementById('turnstile-status');
    const container = document.getElementById('turnstile-widget');
    let sdkReady = false;
    let sdkFailed = false;
    let available = false;
    let siteKey = '';
    let widget = null;
    let revision = 0;
    let verificationToken = '';
    let busy = false;

    function message(text, error = false) {
        status.textContent = text;
        status.className = error ? 'text-danger small' : 'text-body-secondary small';
    }

    function updateControls() {
        button.disabled = !available || !verificationToken || busy;
    }

    function render() {
        if (!sdkReady || !available || typeof window.turnstile?.render !== 'function') return;
        const current = ++revision;
        verificationToken = '';
        updateControls();
        try {
            if (widget !== null) window.turnstile.remove(widget);
            widget = window.turnstile.render(container, {
                sitekey: siteKey, action: form.dataset.action,
                size: container.clientWidth < 300 ? 'compact' : 'flexible', appearance: 'interaction-only', language: 'zh-CN',
                callback: value => {
                    if (current !== revision || busy) return;
                    verificationToken = value;
                    updateControls();
                },
                'expired-callback': () => {
                    if (current !== revision) return;
                    verificationToken = '';
                    updateControls();
                },
                'error-callback': () => {
                    if (current !== revision) return;
                    verificationToken = '';
                    message('人机验证暂时不可用，请检查网络后刷新页面。', true);
                    updateControls();
                }
            });
        } catch {
            widget = null;
            message('人机验证暂时不可用，请检查网络后刷新页面。', true);
        }
    }

    window.hutaoTurnstileReady = () => {
        sdkReady = typeof window.turnstile?.render === 'function' && typeof window.turnstile?.remove === 'function';
        if (sdkReady) {
            sdkFailed = false;
            if (available && widget === null) {
                message('请填写信息并完成人机验证。');
                render();
            }
        }
    };
    document.getElementById('turnstile-script').addEventListener('error', () => {
        sdkFailed = true;
        message('人机验证脚本加载失败，请检查网络后刷新页面。', true);
    });
    setTimeout(() => {
        if (available && !sdkReady) message('人机验证未能加载，请检查网络后刷新页面。', true);
    }, 15000);

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (!available || !verificationToken || busy || !form.reportValidity()) return;
        const body = Object.fromEntries([...new FormData(form)].map(([key, value]) => [key, value.trim()]));
        body.Token = verificationToken;
        verificationToken = '';
        busy = true;
        updateControls();
        message('正在提交，请稍候…');
        try {
            const response = await fetch(form.dataset.endpoint, {
                method: 'POST', headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(body), cache: 'no-store'
            });
            const result = await response.json();
            const success = response.ok && result.retcode === 0;
            message(result.message || '请求失败，请稍后重试。', !success);
            if (success && form.elements.namedItem('code')) form.elements.namedItem('code').value = '';
        } catch {
            message('服务连接失败，请检查网络后重试。', true);
        } finally {
            busy = false;
            render();
            updateControls();
        }
    });

    (async () => {
        try {
            const response = await fetch('/Turnstile/Config', { cache: 'no-store' });
            const result = await response.json();
            if (!response.ok || result.retcode !== 0 || !result.data) throw new Error();
            available = result.data.Enabled;
            siteKey = result.data.SiteKey || '';
            message(available ? '请填写信息并完成人机验证。' : '人机验证服务暂未配置，请稍后再来。', !available);
            if (available && sdkFailed) message('人机验证脚本加载失败，请检查网络后刷新页面。', true);
            render();
        } catch {
            message('无法加载人机验证配置，请检查网络后刷新页面。', true);
        }
        updateControls();
    })();
})();
