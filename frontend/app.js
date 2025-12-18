function qs(id) {
  return document.getElementById(id);
}

function getSettings() {
  const gatewayUrl = (qs("gatewayUrl").value || "http://localhost:8080").trim().replace(/\/+$/, "");
  const userId = (qs("userId").value || "").trim();
  return { gatewayUrl, userId };
}

function log(line, kind = "ok") {
  const el = qs("log");
  const time = new Date().toLocaleTimeString("ru-RU");
  const prefix = kind === "err" ? "❌ ERROR" : "✅ OK";
  const entry = document.createElement("div");
  entry.className = `log-entry ${kind}`;
  entry.textContent = `[${time}] ${prefix}: ${line}`;
  el.insertBefore(entry, el.firstChild);
  while (el.children.length > 50) {
    el.removeChild(el.lastChild);
  }
}

async function api(path, { method = "GET", body } = {}) {
  const { gatewayUrl, userId } = getSettings();
  if (!userId) throw new Error("Укажи User Id");

  const headers = { "X-User-Id": userId };
  if (body != null) headers["Content-Type"] = "application/json";

  const res = await fetch(`${gatewayUrl}${path}`, {
    method,
    headers,
    body: body != null ? JSON.stringify(body) : undefined,
  });

  const text = await res.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* ignore */ }
  if (!res.ok) {
    const msg = json?.error || text || res.statusText;
    throw new Error(`${res.status}: ${msg}`);
  }
  return json;
}

function setButtonLoading(buttonId, loading) {
  const btn = qs(buttonId);
  if (!btn) return;
  btn.disabled = loading;
  if (loading) {
    btn.dataset.originalText = btn.textContent;
    btn.innerHTML = '<span class="loading"></span>' + btn.textContent;
  } else {
    btn.textContent = btn.dataset.originalText || btn.textContent;
  }
}

function loadStored() {
  const gatewayUrl = localStorage.getItem("gatewayUrl") || "http://localhost:8080";
  const userId = localStorage.getItem("userId") || "user-1";
  qs("gatewayUrl").value = gatewayUrl;
  qs("userId").value = userId;
  qs("gatewayUrl").addEventListener("change", saveStored);
  qs("userId").addEventListener("change", saveStored);
}

function saveStored() {
  const { gatewayUrl, userId } = getSettings();
  localStorage.setItem("gatewayUrl", gatewayUrl);
  localStorage.setItem("userId", userId);
  log(`Настройки сохранены: gateway=${gatewayUrl}, user=${userId}`);
}

async function refreshBalance() {
  try {
    const r = await api("/api/payments/account/balance");
    const balanceEl = qs("balanceDisplay");
    balanceEl.textContent = `${r.balanceRub.toFixed(2)} руб.`;
    balanceEl.style.display = "inline-flex";
  } catch (e) {
    const balanceEl = qs("balanceDisplay");
    balanceEl.textContent = "Ошибка загрузки";
    balanceEl.style.color = "var(--error)";
    log(e.message, "err");
  }
}

function getStatusBadge(status) {
  const statusMap = {
    "NEW": { class: "status-new", text: "Новый" },
    "FINISHED": { class: "status-finished", text: "Оплачен" },
    "CANCELLED": { class: "status-cancelled", text: "Отменён" }
  };
  const info = statusMap[status] || { class: "status-new", text: status };
  return `<span class="status-badge ${info.class}">${info.text}</span>`;
}

function formatDate(dateStr) {
  try {
    const date = new Date(dateStr);
    return date.toLocaleString("ru-RU", {
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit"
    });
  } catch {
    return dateStr;
  }
}

async function refreshOrdersList() {
  try {
    const orders = await api("/api/orders");
    const container = qs("ordersContainer");
    
    if (!orders || orders.length === 0) {
      container.innerHTML = '<div class="muted" style="padding: 20px; text-align: center;">Заказов пока нет</div>';
      return;
    }

    let html = '<table class="orders-table"><thead><tr>';
    html += '<th>ID заказа</th><th>Сумма</th><th>Описание</th><th>Статус</th><th>Дата создания</th>';
    html += '</tr></thead><tbody>';

    orders.forEach(order => {
      html += '<tr>';
      html += `<td class="order-id">${order.id}</td>`;
      html += `<td class="amount">${order.amountRub.toFixed(2)} руб.</td>`;
      html += `<td>${order.description || "—"}</td>`;
      html += `<td>${getStatusBadge(order.status)}</td>`;
      html += `<td>${formatDate(order.createdAt)}</td>`;
      html += '</tr>';
    });

    html += '</tbody></table>';
    container.innerHTML = html;
  } catch (e) {
    const container = qs("ordersContainer");
    container.innerHTML = `<div style="color: var(--error); padding: 20px;">Ошибка загрузки: ${e.message}</div>`;
    log(e.message, "err");
  }
}

let autoRefreshInterval = null;

function toggleAutoRefresh() {
  const checkbox = qs("autoRefresh");
  if (checkbox.checked) {
    autoRefreshInterval = setInterval(refreshOrdersList, 3000);
    log("Автообновление списка заказов включено (каждые 3 сек)");
  } else {
    if (autoRefreshInterval) {
      clearInterval(autoRefreshInterval);
      autoRefreshInterval = null;
    }
    log("Автообновление списка заказов выключено");
  }
}

async function main() {
  loadStored();
  refreshBalance();

  qs("saveSettings").onclick = () => {
    try { saveStored(); } catch (e) { log(e.message, "err"); }
  };

  qs("createAccount").onclick = async () => {
    setButtonLoading("createAccount", true);
    try {
      const r = await api("/api/payments/account", { method: "POST" });
      log(`Счёт создан. Баланс: ${r.balanceRub.toFixed(2)} руб.`);
      await refreshBalance();
    } catch (e) { 
      log(e.message, "err"); 
    } finally {
      setButtonLoading("createAccount", false);
    }
  };

  qs("topup").onclick = async () => {
    setButtonLoading("topup", true);
    try {
      const amountRub = Number(qs("topupAmount").value);
      if (amountRub <= 0) throw new Error("Сумма должна быть больше 0");
      const r = await api("/api/payments/account/topup", { method: "POST", body: { amountRub } });
      log(`Пополнение успешно. Баланс: ${r.balanceRub.toFixed(2)} руб.`);
      await refreshBalance();
    } catch (e) { 
      log(e.message, "err"); 
    } finally {
      setButtonLoading("topup", false);
    }
  };

  qs("refreshBalance").onclick = async () => {
    setButtonLoading("refreshBalance", true);
    try {
      await refreshBalance();
      log("Баланс обновлён");
    } catch (e) { 
      log(e.message, "err"); 
    } finally {
      setButtonLoading("refreshBalance", false);
    }
  };

  qs("createOrder").onclick = async () => {
    setButtonLoading("createOrder", true);
    try {
      const amountRub = Number(qs("orderAmount").value);
      if (amountRub <= 0) throw new Error("Сумма должна быть больше 0");
      const description = qs("orderDesc").value;
      const r = await api("/api/orders", { method: "POST", body: { amountRub, description } });
      qs("orderId").value = r.id;
      log(`Заказ создан: id=${r.id}, статус=${r.status}, сумма=${r.amountRub.toFixed(2)} руб.`);
      await refreshOrdersList();
      setTimeout(async () => {
        try {
          const order = await api(`/api/orders/${r.id}`);
          log(`Статус заказа ${r.id}: ${order.status}`);
          await refreshOrdersList();
        } catch (e) {
          log(`Ошибка проверки статуса: ${e.message}`, "err");
        }
      }, 2000);
    } catch (e) { 
      log(e.message, "err"); 
    } finally {
      setButtonLoading("createOrder", false);
    }
  };

  qs("listOrders").onclick = async () => {
    setButtonLoading("listOrders", true);
    try {
      await refreshOrdersList();
      log("Список заказов обновлён");
    } catch (e) { 
      log(e.message, "err"); 
    } finally {
      setButtonLoading("listOrders", false);
    }
  };

  qs("getOrder").onclick = async () => {
    setButtonLoading("getOrder", true);
    try {
      const id = (qs("orderId").value || "").trim();
      if (!id) throw new Error("Укажи Order Id");
      const r = await api(`/api/orders/${id}`);
      log(`Статус заказа ${id}: ${r.status}, сумма=${r.amountRub.toFixed(2)} руб.`);
      await refreshOrdersList();
    } catch (e) { 
      log(e.message, "err"); 
    } finally {
      setButtonLoading("getOrder", false);
    }
  };

  qs("autoRefresh").addEventListener("change", toggleAutoRefresh);
}

main();


