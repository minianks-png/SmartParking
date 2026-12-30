import { api, setKey } from "./api.js";
import { $, money, clock } from "./ui.js";
import * as lot from "./pages/lot.js";
import * as history from "./pages/history.js";
import * as payments from "./pages/payments.js";
import * as connections from "./pages/connections.js";
import * as lab from "./pages/lab.js";
import * as shifts from "./pages/shifts.js";
import * as customers from "./pages/customers.js";
import { refreshPrices } from "./pages/pricing.js";
import { startLogin } from "./login.js";

const pages = { "bai-xe": lot, "lich-su": history, "thanh-toan": payments, "ca-lam": shifts, "khach": customers, "kiem-thu": lab, "ket-noi": connections, "huong-dan": { refresh: refreshPrices } };
let current, busy = false, locked = false;

function state(kind, text) { $("serverState").dataset.state = kind; $("serverState").textContent = text; }

function show() {
  const name = location.hash.slice(1), next = pages[name] ? name : "bai-xe";
  if (next !== current) pages[next].enter?.();
  current = next;
  for (const id of Object.keys(pages)) $(id).hidden = locked && id !== "huong-dan" || id !== current;
  $("keyGate").hidden = !locked || current === "huong-dan";
  document.querySelectorAll(".sidebar nav a").forEach(a => a.hash === "#" + current ? a.setAttribute("aria-current", "page") : a.removeAttribute("aria-current"));
}

let seenAlert = null;
/** Sự cố đang diễn ra luôn hiện; việc cần chú ý mới phát sinh hiện cho tới khi bấm Đã hiểu. */
function showAlerts({ lost_devices: lost, alerts }) {
  const newest = alerts.at(-1);
  if (seenAlert === null) seenAlert = newest?.id ?? 0; // Không bật lại cảnh báo cũ khi vừa mở trang.
  if (newest && newest.id < seenAlert) seenAlert = 0; // Server vừa khởi động lại.
  const fresh = newest && newest.id > seenAlert ? newest : null;
  $("alert").hidden = !lost.length && !fresh;
  $("alertClose").hidden = !fresh;
  const text = fresh ? fresh.message : lost.length ? `Thiết bị ở cổng (${lost.map(d => d.address === "127.0.0.1" ? "trên máy chủ" : d.address).join(", ")}) mất kết nối lúc ${clock(lost[0].time)}. Kiểm tra mạng và IoT Simulator.` : "";
  if ($("alertText").textContent !== text) $("alertText").textContent = text;
  $("alertClose").onclick = () => { seenAlert = newest.id; showAlerts({ lost_devices: lost, alerts }); };
}

async function refresh() {
  if (busy || document.hidden) return;
  busy = true;
  const page = pages[current];
  try {
    const dashboard = await api("dashboard");
    if (locked) { locked = false; show(); }
    const { free, occupied, pending_payments: pending, revenue } = dashboard.stats;
    $("mFree").textContent = free; $("mBusy").textContent = occupied; $("mWait").textContent = pending; $("mRevenue").textContent = money(revenue);
    $("pendingBadge").hidden = !pending; $("pendingBadge").textContent = pending; $("pendingBadge").title = `${pending} hóa đơn chờ thu`;
    showAlerts(dashboard);
    await page.refresh?.();
    state("ok", "Đã kết nối");
  } catch (error) {
    if (error.status === 401) {
      if (!locked) { locked = true; show(); } else if ($("key").value) $("keyError").textContent = "Mã không đúng. Kiểm tra lại trên máy chủ.";
      state("wait", "Cần mã kết nối");
    } else state("err", error.status === 0 ? "Mất kết nối" : "Server báo lỗi");
  } finally { busy = false; }
}

$("keyGate").addEventListener("submit", e => { e.preventDefault(); $("keyError").textContent = ""; setKey($("key").value); refresh(); });
startLogin();
for (const page of Object.values(pages)) page.start?.();
window.addEventListener("hashchange", () => { show(); refresh(); });
document.addEventListener("visibilitychange", refresh);
show(); refresh(); setInterval(refresh, 1000);
