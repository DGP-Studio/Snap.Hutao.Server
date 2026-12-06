"use strict";

const api = "/admin/user-agent/api";
const byId = (id) => document.getElementById(id);
const loginForm = byId("login-form");
const ruleForm = byId("rule-form");
const dialog = byId("rule-dialog");
const mode = byId("version-mode");
const minimum = byId("minimum");
const maximum = byId("maximum");
const notice = byId("notice");
const ruleError = byId("rule-error");
let policy;
let editingId;
let busy = false;

function announce(message, error = false) {
    notice.textContent = message;
    notice.hidden = !message;
    notice.classList.toggle("error", error);
}

async function request(path = "", method = "GET", body, token) {
    const headers = { Accept: "application/json" };
    if (token) headers["X-Hutao-CSRF"] = token;
    if (body !== undefined) headers["Content-Type"] = "application/json";

    const response = await fetch(`${api}${path}`, {
        method,
        headers,
        body: body === undefined ? undefined : JSON.stringify(body),
        credentials: "same-origin",
        cache: "no-store"
    });
    if (response.status === 204) return undefined;

    const data = await response.json().catch(() => null);
    if (!response.ok) {
        const fallback = {
            400: "请求无效，请检查输入后重试。",
            401: "请先登录。",
            403: "当前账号没有维护者权限。",
            429: "登录尝试过于频繁，请稍后重试。"
        };
        const error = new Error(data?.message || fallback[response.status] || "请求失败，请稍后重试。");
        error.status = response.status;
        throw error;
    }
    return data;
}

async function write(path, method, body) {
    const { token } = await request("/antiforgery");
    return request(path, method, body, token);
}

async function updatePolicy(path, method, settings) {
    try {
        await write(path, method, settings);
    } catch (error) {
        if (error.status === 409) await refresh();
        throw error;
    }
    await refresh();
}

function showLogin() {
    policy = undefined;
    if (dialog.open) dialog.close();
    byId("workspace").hidden = true;
    byId("logout").hidden = true;
    byId("login-panel").hidden = false;
}

async function refresh() {
    try {
        policy = await request();
    } catch (error) {
        if (error.status !== 401) throw error;
        showLogin();
        return;
    }

    byId("login-panel").hidden = true;
    byId("workspace").hidden = false;
    byId("logout").hidden = false;
    byId("policy-state").textContent = policy.enabled ? "已开启" : "已关闭";
    byId("policy-state").classList.toggle("active", policy.enabled);
    const enabledCount = policy.endpoints.filter(endpoint => endpoint.enabled).length;
    byId("policy-detail").textContent = policy.enabled
        ? (!policy.rules.length && enabledCount ? "允许名单为空，已开启校验的接口会拒绝桌面请求。" : `${enabledCount} 个接口正在校验 UA。`)
        : `已选择 ${enabledCount} 个接口，开启总开关后生效。`;
    byId("toggle-policy").textContent = policy.enabled ? "关闭校验" : "开启校验";
    byId("empty").hidden = policy.rules.length > 0;
    byId("rule-list").hidden = policy.rules.length === 0;
    byId("rules-body").replaceChildren(...policy.rules.map(renderRule));
    renderEndpoints();
}

function renderRule(rule) {
    const row = document.createElement("tr");
    row.insertCell().textContent = rule.ClientName;
    const conditions = {
        Any: "不限版本",
        GreaterThan: `> ${rule.MinimumVersion}`,
        Range: `${rule.IncludeMinimum ? "[" : "("}${rule.MinimumVersion}, ${rule.MaximumVersion}${rule.IncludeMaximum ? "]" : ")"}`
    };
    row.insertCell().textContent = conditions[rule.Mode];

    const actions = row.insertCell();
    actions.className = "row-actions";
    const edit = document.createElement("button");
    edit.type = "button";
    edit.textContent = "编辑";
    edit.setAttribute("aria-label", `编辑 ${rule.ClientName}`);
    edit.addEventListener("click", () => openEditor(rule));
    const remove = document.createElement("button");
    remove.type = "button";
    remove.className = "danger";
    remove.textContent = "删除";
    remove.setAttribute("aria-label", `删除 ${rule.ClientName}`);
    remove.addEventListener("click", () => {
        const { revision } = policy;
        const last = policy.enabled && policy.rules.length === 1 && policy.endpoints.some(endpoint => endpoint.enabled);
        const message = last ? "删除最后一条规则后，已开启校验的接口会拒绝桌面请求。继续删除？" : `删除 ${rule.ClientName} 的允许规则？`;
        if (window.confirm(message)) {
            run(remove, async () => {
                await updatePolicy(`/rules/${rule.Id}?revision=${encodeURIComponent(revision)}`, "DELETE");
                announce("已删除规则。");
                byId("add-rule").focus();
            });
        }
    });
    actions.append(edit, remove);
    return row;
}

function renderEndpoints() {
    const query = byId("endpoint-search").value.trim().toLowerCase();
    const matches = policy.endpoints.filter(endpoint => endpoint.id.toLowerCase().includes(query));
    byId("endpoints-empty").hidden = matches.length > 0;
    byId("endpoint-table").hidden = matches.length === 0;
    byId("endpoints-body").replaceChildren(...matches.map(renderEndpoint));
}

function renderEndpoint(endpoint) {
    const row = document.createElement("tr");
    const endpointCell = row.insertCell();
    const path = document.createElement("code");
    path.className = "endpoint-path";
    path.textContent = endpoint.id;
    endpointCell.append(path);
    if (endpoint.desktopBranchOnly) {
        const scope = document.createElement("span");
        scope.className = "endpoint-scope";
        scope.textContent = "仅桌面请求";
        endpointCell.append(scope);
    }

    const toggle = document.createElement("button");
    toggle.type = "button";
    toggle.className = "endpoint-toggle";
    toggle.textContent = endpoint.enabled ? "已开启" : "已关闭";
    toggle.setAttribute("role", "switch");
    toggle.setAttribute("aria-label", endpoint.id);
    toggle.setAttribute("aria-checked", String(endpoint.enabled));
    toggle.addEventListener("click", () => {
        const enabled = !endpoint.enabled;
        const { revision } = policy;
        if (enabled && policy.enabled && !policy.rules.length && !window.confirm("允许名单为空。开启后，此接口会拒绝桌面请求。继续开启？")) return;
        run(toggle, async () => {
            await updatePolicy("/endpoints", "PUT", { EndpointId: endpoint.id, Enabled: enabled, Revision: revision });
            announce(`${endpoint.id} 的 UA 校验已${enabled ? "开启" : "关闭"}。`);
            byId("endpoint-search").focus();
        });
    });
    row.insertCell().append(toggle);
    return row;
}

function changeMode() {
    const limited = mode.value !== "Any";
    const range = mode.value === "Range";
    byId("version-fields").hidden = !limited;
    byId("maximum-field").hidden = !range;
    byId("minimum-option").hidden = !range;
    minimum.required = limited;
    minimum.disabled = !limited;
    maximum.required = range;
    maximum.disabled = !range;
}

function openEditor(rule) {
    if (busy) return;
    editingId = rule?.Id;
    byId("rule-title").textContent = rule ? "编辑规则" : "添加规则";
    byId("client-name").value = rule?.ClientName ?? "";
    mode.value = rule?.Mode ?? "Any";
    minimum.value = rule?.MinimumVersion ?? "";
    maximum.value = rule?.MaximumVersion ?? "";
    byId("include-minimum").checked = rule?.IncludeMinimum ?? true;
    byId("include-maximum").checked = rule?.IncludeMaximum ?? true;
    ruleError.hidden = true;
    changeMode();
    dialog.showModal();
    byId("client-name").focus();
}

async function run(button, operation, onError = (error) => announce(error.message, true)) {
    if (busy) return;
    busy = true;
    button.disabled = true;
    announce("");
    try {
        await operation();
    } catch (error) {
        if (error.status === 401 && policy) showLogin();
        if (!dialog.open) announce(error.message, true);
        else onError(error);
    } finally {
        button.disabled = false;
        busy = false;
    }
}

loginForm.addEventListener("submit", (event) => {
    event.preventDefault();
    run(event.submitter, async () => {
        await write("/login", "POST", { UserName: byId("username").value, Password: byId("password").value });
        loginForm.reset();
        await refresh();
        byId("toggle-policy").focus();
    });
});

byId("logout").addEventListener("click", (event) => {
    run(event.currentTarget, async () => {
        await write("/logout", "POST");
        showLogin();
        announce("已退出登录。");
        byId("username").focus();
    });
});

byId("toggle-policy").addEventListener("click", (event) => {
    const { enabled: wasEnabled, revision } = policy;
    const enabled = !wasEnabled;
    if (enabled && !policy.rules.length && policy.endpoints.some(endpoint => endpoint.enabled)
        && !window.confirm("允许名单为空。开启后，已开启校验的接口会拒绝桌面请求。继续开启？")) return;
    run(event.currentTarget, async () => {
        await updatePolicy("/settings", "PUT", { Enabled: enabled, Revision: revision });
        announce(enabled ? "已开启校验。" : "已关闭校验。");
    });
});

byId("endpoint-search").addEventListener("input", renderEndpoints);
byId("add-rule").addEventListener("click", () => openEditor());
byId("cancel-rule").addEventListener("click", () => { if (!busy) dialog.close(); });
dialog.addEventListener("cancel", (event) => { if (busy) event.preventDefault(); });
mode.addEventListener("change", changeMode);
ruleForm.addEventListener("submit", (event) => {
    event.preventDefault();
    ruleError.hidden = true;
    run(event.submitter, async () => {
        const rule = {
            ClientName: byId("client-name").value.trim(),
            Mode: mode.value,
            MinimumVersion: minimum.disabled ? null : minimum.value.trim(),
            MaximumVersion: maximum.disabled ? null : maximum.value.trim(),
            IncludeMinimum: byId("include-minimum").checked,
            IncludeMaximum: byId("include-maximum").checked
        };
        await write(editingId ? `/rules/${editingId}` : "/rules", editingId ? "PUT" : "POST", rule);
        dialog.close();
        await refresh();
        announce("已保存规则。");
        byId("add-rule").focus();
    }, (error) => {
        ruleError.textContent = error.message;
        ruleError.hidden = false;
    });
});

refresh().then(() => announce("")).catch((error) => announce(error.message, true));
