import { $, el, money, kindName, dateTime, duration } from "../ui.js";
import { call, poll } from "./common.js";

const token = location.hash.slice(1);
let last = "";

function map(t) {
  const row = type => el("div", { className: "row-map" }, t.slots.filter(s => s.type === type).map(s => el("span", { className: s.slot === t.slot ? "here" : "" }, s.slot)));
  return el("div", { className: "map", role: "img", ariaLabel: `Sơ đồ bãi, xe của bạn ở ô ${t.slot}` }, row(0), el("div", { className: "road" }, el("span", {}, "Cổng vào"), el("span", {}, "Cổng ra")), row(1));
}

const finals = { paid: ["Đã thanh toán", "Cảm ơn bạn đã gửi xe."], unpaid: ["Chờ thanh toán", "Trả tiền cho nhân viên ở cổng ra."], cancelled: ["Hóa đơn đã hủy", "Bạn không cần trả tiền cho lượt này."] };

function draw(t) {
  const key = JSON.stringify({ ...t, now: t.now.slice(0, 16) });
  if (key === last) return;
  last = key;
  const parked = t.status === "parked", line = (a, b) => [el("dt", {}, a), el("dd", {}, b)];
  const pickup = el("button", { type: "button", className: "primary wide", disabled: Boolean(t.pickup_at), onclick: async () => {
    pickup.disabled = true;
    try { draw(await call(`tickets/${token}/pickup`, {})); } catch (error) { $("note").textContent = error.message; pickup.disabled = false; }
  } }, t.pickup_at ? "Nhân viên đã nhận tin" : "Tôi sắp ra lấy xe");
  $("view").replaceChildren(
    el("div", { className: "head" }, el("div", {}, el("p", { className: "soft" }, parked ? "Xe của bạn ở ô" : "Xe đã ra khỏi ô"), el("strong", { className: "slot" }, t.slot)), el("span", { className: "plate" }, t.license_plate)),
    ...(parked ? [map(t)] : []),
    el("div", { className: "fee" }, el("p", { className: "soft" }, parked ? "Phí nếu ra bây giờ" : finals[t.status][0]), el("strong", {}, money(t.fee)), t.has_pass ? el("span", {}, "Đã tính vé tháng") : ""),
    el("dl", {}, line("Loại xe", kindName(t.vehicle_type)), line("Vào lúc", dateTime(t.entry_time)), parked ? [] : line("Ra lúc", dateTime(t.exit_time)), line("Thời gian gửi", duration(t.entry_time, t.exit_time || t.now))),
    ...(parked ? [pickup, el("p", { id: "note", className: "soft center" }, "Giữ trang này để xem lại. Phí được cập nhật liên tục.")] : [el("p", { className: "soft center" }, finals[t.status][1])]));
}

async function load() {
  try { draw(await call("tickets/" + token)); }
  catch (error) { if (error.offline && last) { const note = $("note"); if (note) note.textContent = error.message; } else { last = ""; $("view").replaceChildren(el("h1", {}, "Không mở được vé"), el("p", { className: "soft" }, error.message)); } }
}
window.addEventListener("hashchange", () => location.reload());
poll(load, 5000);
