import { $, el, kindName } from "../ui.js";
import { call, poll } from "./common.js";

const store = { get: () => { try { return localStorage.getItem("sp-reserve"); } catch { return null; } }, set: v => { try { v ? localStorage.setItem("sp-reserve", v) : localStorage.removeItem("sp-reserve"); } catch { /* trình duyệt chặn lưu trữ */ } } };
let token = location.hash.slice(1) || store.get(), booking = null, until = 0;

function form(message = "") { $("reserve").hidden = false; $("view").replaceChildren(); $("error").textContent = message; }
const again = () => { token = null; booking = null; store.set(null); history.replaceState(null, "", location.pathname); form(); };

function draw() {
  const b = booking;
  $("reserve").hidden = true;
  if (b.status === "holding") {
    const left = Math.max(0, Math.ceil((until - Date.now()) / 1000)), part = left / b.total_seconds;
    if ($("time")) { $("time").textContent = `${Math.floor(left / 60)}:${String(left % 60).padStart(2, "0")}`; $("ring").style.setProperty("--part", part); $("ring").classList.toggle("soon", left <= 120); return; }
    const cancel = el("button", { type: "button", className: "wide", onclick: async () => {
      cancel.disabled = true;
      try { await call(`reservations/${token}/cancel`, {}); again(); } catch (error) { $("note").textContent = error.message; cancel.disabled = false; load(); }
    } }, "Hủy giữ chỗ");
    $("view").replaceChildren(el("h1", {}, `Ô ${b.slot} đang chờ bạn`), el("div", { id: "ring", className: "ring" }, el("strong", { id: "time" }), el("span", {}, "còn lại")),
      el("p", { className: "center" }, el("span", { className: "plate" }, b.license_plate), " ", kindName(b.vehicle_type)),
      el("p", { id: "note", className: "soft center" }, "Đến cổng trước khi hết giờ, bãi sẽ cho xe vào đúng ô này. Quá giờ chỗ tự nhả cho người khác."), cancel);
    return draw();
  }
  clearInterval(timer);
  const [title, text] = { arrived: ["Xe đã vào bãi", `Xe ${b.license_plate} đang ở ô ${b.slot}.`], expired: ["Đã hết giờ giữ chỗ", "Chỗ đã được nhả cho người khác. Bạn vẫn có thể đến thẳng bãi."], cancelled: ["Đã hủy giữ chỗ", "Bạn có thể đặt lại bất cứ lúc nào."] }[b.status];
  store.set(null);
  $("view").replaceChildren(el("h1", {}, title), el("p", { className: "soft" }, text), b.ticket ? el("a", { className: "button primary", href: "/ve.html#" + b.ticket }, "Mở vé gửi xe") : el("button", { type: "button", className: "primary wide", onclick: again }, "Đặt chỗ khác"));
}

function show(next) { booking = next; until = Date.now() + next.seconds_left * 1000; draw(); }
async function load() {
  if (!token || booking && booking.status !== "holding") return;
  try { show(await call("reservations/" + token)); }
  catch (error) { if (error.offline && booking) $("note").textContent = error.message; else { again(); $("error").textContent = error.message; } }
}

let timer;
function follow() { clearInterval(timer); timer = setInterval(() => { if (booking?.status === "holding") draw(); }, 250); }
$("reserve").addEventListener("submit", async e => {
  e.preventDefault();
  const button = e.target.querySelector("button"), { plate, kind } = e.target.elements;
  button.disabled = true; $("error").textContent = "";
  try { const next = await call("reservations", { licensePlate: plate.value, vehicleType: kind.value }); token = next.token; store.set(token); follow(); show(next); }
  catch (error) { $("error").textContent = error.message; } finally { button.disabled = false; }
});
if (!token) form();
window.addEventListener("hashchange", () => location.reload());
follow(); poll(load, 3000);
