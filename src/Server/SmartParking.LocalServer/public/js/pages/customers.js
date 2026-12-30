import { api, user } from "../api.js";
import { loginPrompt } from "../login.js";
import { $, el, money, kindName, plate, clock, table, toast, formDialog, qrImage, onChange } from "../ui.js";

const day = text => text.split("-").reverse().join("/");
const plateField = { name: "licensePlate", label: "Biển số", maxLength: 24, className: "upper", placeholder: "29B1-12345" };
const kindField = { name: "vehicleType", label: "Loại xe", options: [["Motorcycle", "Xe máy"], ["Car", "Ô tô"]] };
const states = { holding: "Đang giữ", arrived: "Đã vào bãi", expired: "Quá giờ", cancelled: "Đã hủy" };
let settings = {};

async function run(work, done) { const result = await work(); if (result) { toast(typeof done === "function" ? done(result) : done); await refresh(); } }
const direct = (path, body, done) => async () => { try { await api(path, body); toast(done); await refresh(); } catch (e) { toast(e.message, "err"); } };
const link = (text, onclick) => el("button", { type: "button", className: "link", onclick }, text);

const sellPass = (plateText = "", kind = "Motorcycle", owner = "") => formDialog({ title: plateText ? "Gia hạn vé tháng" : "Bán vé tháng",
  text: `Xe máy ${money(settings.pass_price_motorcycle)}, ô tô ${money(settings.pass_price_car)} mỗi tháng. Vé còn hạn thì tháng mới được nối tiếp. Tiền được ghi vào ca của bạn.`, action: "Đã thu tiền, bán vé",
  fields: [{ ...plateField, value: plateText }, { ...kindField, value: kind }, { name: "ownerName", label: "Chủ xe", minLength: 2, maxLength: 80, value: owner }, { name: "months", label: "Số tháng", type: "number", min: 1, max: 12, value: 1 }],
  submit: data => api("passes", data) });

export async function showQr(path, title, text) {
  try {
    const data = await api(path);
    const dialog = el("dialog", { className: "qr-dialog" }, el("h2", {}, title), el("p", { className: "soft" }, text), qrImage(data.qr, title),
      data.reachable ? el("a", { href: data.url, target: "_blank", rel: "noopener" }, data.url) : el("p", { className: "field-error" }, "Server đang chạy cho một máy nên điện thoại chưa mở được. Hãy chạy 2_MAY_CHU_LAN.bat."),
      el("div", { className: "row" }, el("button", { type: "button", className: "primary", onclick: () => dialog.close() }, "Đóng")));
    document.body.append(dialog); dialog.showModal(); dialog.addEventListener("close", () => dialog.remove());
  } catch (error) { toast(error.message, "err"); }
}

const editRules = rules => formDialog({ title: "Quy định của bãi", action: "Lưu quy định", fields: [
  { name: "reserve_minutes", label: "Giữ chỗ bao lâu (phút)", type: "number", min: 1, max: 120, value: rules.reserve_minutes },
  { name: "pass_price_motorcycle", label: "Vé tháng xe máy (₫)", type: "number", min: 0, step: 1000, value: rules.pass_price_motorcycle },
  { name: "pass_price_car", label: "Vé tháng ô tô (₫)", type: "number", min: 0, step: 1000, value: rules.pass_price_car },
  { name: "block_debt", label: "Xe còn nợ", value: String(rules.block_debt), options: [["1", "Không cho vào bãi"], ["0", "Vẫn cho vào"]] }
], submit: data => api("settings", { ...data, block_debt: Number(data.block_debt) }) });

const rulesList = rules => el("dl", { className: "figures small" },
  [["Giữ chỗ", rules.reserve_minutes + " phút"], ["Vé tháng xe máy", money(rules.pass_price_motorcycle)], ["Vé tháng ô tô", money(rules.pass_price_car)]]
    .map(([name, value]) => el("div", {}, el("dt", {}, name), el("dd", {}, value))));

const draw = onChange(({ me, customers, reservations, rules }) => {
  if (!me) return $("customerBody").replaceChildren(loginPrompt("Đăng nhập để xem vé tháng, đặt chỗ và danh sách xe bị chặn."));
  const admin = me.role === "Admin", booking = el("div"), passes = el("div"), blocks = el("div"), debts = el("div");
  table(booking, [
    { title: "Biển số", value: r => plate(r.license_plate) }, { title: "Ô", value: r => r.slot }, { title: "Đặt lúc", value: r => clock(r.created_at) }, { title: "Giữ đến", value: r => clock(r.expires_at) },
    { title: "Nguồn", value: r => r.by_driver ? "Tài xế" : "Nhân viên" }, { title: "Trạng thái", value: r => el("span", { className: "tag " + ({ holding: "hold", arrived: "ok" }[r.status] || "") }, states[r.status]) },
    { title: "", value: r => r.status === "holding" ? link("Hủy giữ chỗ", direct(`reservations/${r.id}/cancel`, {}, "Đã nhả chỗ.")) : "" }
  ], reservations, "Chưa có lượt đặt chỗ nào.");
  table(passes, [
    { title: "Biển số", value: p => plate(p.license_plate) }, { title: "Chủ xe", value: p => p.owner }, { title: "Loại xe", value: p => kindName(p.vehicle_type) }, { title: "Hết hạn", value: p => day(p.end_date) },
    { title: "Còn lại", value: p => el("span", { className: "tag " + (p.days_left < 0 ? "no" : p.days_left <= 5 ? "hold" : "ok") }, p.days_left < 0 ? "Đã hết hạn" : p.days_left === 0 ? "Hết hôm nay" : `${p.days_left} ngày`) },
    { title: "", value: p => link("Gia hạn", () => run(() => sellPass(p.license_plate, p.vehicle_type, p.owner), r => `Đã gia hạn đến ${day(r.end_date)}.`)) }
  ], customers.passes, "Chưa bán vé tháng nào.");
  table(blocks, [
    { title: "Biển số", value: b => plate(b.license_plate) }, { title: "Lý do", value: b => b.reason }, { title: "Từ", value: b => day(b.created_at.slice(0, 10)) },
    { title: "", value: b => admin ? link("Bỏ chặn", direct("blocks/remove", { licensePlate: b.license_plate }, "Đã bỏ chặn.")) : "" }
  ], customers.blocks, "Không có xe nào bị chặn.");
  table(debts, [
    { title: "Biển số", value: d => plate(d.license_plate) }, { title: "Từ", value: d => day(d.since.slice(0, 10)) }, { title: "Còn nợ", num: true, value: d => money(d.total) }
  ], customers.debts, "Không có xe nào còn nợ.");
  const card = (title, button, body, note) => el("div", { className: "card" }, el("div", { className: "card-head" }, el("h2", {}, title), button), note ? el("p", { className: "soft" }, note) : null, body);
  $("customerBody").replaceChildren(el("div", { className: "customer-layout" },
    el("div", { className: "stack" },
      card("Đặt chỗ trước", el("div", { className: "row" }, el("button", { type: "button", onclick: () => showQr("reserve-link", "Tài xế quét để đặt chỗ", "Mở camera điện thoại đang dùng chung Wi-Fi với bãi xe.") }, "Mã QR đặt chỗ"),
        el("button", { type: "button", onclick: () => run(() => formDialog({ title: "Giữ chỗ cho khách", action: "Giữ chỗ", fields: [plateField, kindField], submit: data => api("reservations", data) }), r => `Đã giữ ô ${r.slot} đến ${clock(r.expires_at)}.`) }, "Giữ chỗ")), booking, `Mỗi chỗ được giữ ${rules.reserve_minutes} phút, quá giờ tự nhả.`),
      card("Vé tháng", el("button", { type: "button", onclick: () => run(() => sellPass(), r => `Đã bán vé cho ${r.license_plate}, dùng đến ${day(r.end_date)}.`) }, "Bán vé tháng"), passes)),
    el("aside", { className: "stack" },
      card("Xe bị chặn", admin ? el("button", { type: "button", onclick: () => run(() => formDialog({ title: "Chặn xe vào bãi", action: "Chặn xe", fields: [plateField, { name: "reason", label: "Lý do", minLength: 5, maxLength: 200 }], submit: data => api("blocks", data) }), "Đã chặn xe.") }, "Chặn xe") : null, blocks),
      card("Xe còn nợ", null, debts, rules.block_debt ? "Xe còn nợ không được vào bãi cho tới khi thu tiền." : "Đang cho phép xe còn nợ vào bãi."),
      admin ? card("Quy định", el("button", { type: "button", onclick: () => run(() => editRules(rules), "Đã lưu quy định.") }, "Sửa"), rulesList(rules)) : null)));
});

export async function refresh() {
  if (!user) return draw({ me: null });
  const [customers, reservations, rules] = await Promise.all([api("customers"), api("reservations"), api("settings")]);
  settings = rules; draw({ me: user, customers, reservations: reservations.map(({ seconds_left, ...r }) => r), rules });
}
