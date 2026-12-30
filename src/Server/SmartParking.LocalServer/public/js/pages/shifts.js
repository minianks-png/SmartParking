import { api, user, onShiftNeeded } from "../api.js";
import { loginPrompt } from "../login.js";
import { $, el, money, dateTime, table, toast, formDialog, onChange } from "../ui.js";

const states = { open: "Đang mở", waiting: "Chờ duyệt", approved: "Đã duyệt", questioned: "Cần làm rõ" };
const gap = s => s.difference === null ? "" : s.difference === 0 ? "Khớp" : (s.difference > 0 ? "Thừa " : "Thiếu ") + money(Math.abs(s.difference));
const pairs = list => el("dl", { className: "figures" }, list.map(([name, value, strong]) => el("div", { className: strong ? "strong" : "" }, el("dt", {}, name), el("dd", {}, value))));

/** Mở ca; cũng được gọi khi nhân viên bấm thu tiền mà chưa có ca. */
export const openShift = () => formDialog({ title: "Mở ca làm việc", text: "Đếm tiền lẻ đang có trong két trước khi bắt đầu.", action: "Mở ca",
  fields: [{ name: "opening_cash", label: "Tiền đầu ca (₫)", type: "number", min: 0, step: 1000, value: 0 }], submit: data => api("shifts/open", data) });

const closeShift = shift => formDialog({ title: `Chốt ca số ${shift.id}`, text: `Theo sổ, trong két phải có ${money(shift.expected_cash)}.`, action: "Chốt ca",
  fields: [{ name: "counted_cash", label: "Tiền mặt đếm được (₫)", type: "number", min: 0 }, { name: "note", label: "Lý do nếu thừa hoặc thiếu", required: false, maxLength: 200 }],
  submit: data => api("shifts/close", data) });

const review = (shift, approve) => formDialog({ title: approve ? `Duyệt ca số ${shift.id}` : `Yêu cầu làm rõ ca số ${shift.id}`, text: `${shift.full_name}: ${gap(shift).toLowerCase()}${shift.note ? `. Ghi chú: ${shift.note}` : "."}`,
  action: approve ? "Duyệt ca" : "Gửi yêu cầu", fields: [{ name: "note", label: approve ? "Ghi chú (không bắt buộc)" : "Cần làm rõ điều gì", required: !approve, maxLength: 200 }],
  submit: data => api(`shifts/${shift.id}/review`, { ...data, approve }) });

/** Biên bản bàn giao: mở hộp thoại rồi in bằng trình duyệt (có thể lưu PDF). */
function report(s) {
  const line = (a, b) => el("tr", {}, el("td", {}, a), el("td", { className: "num" }, b));
  const dialog = el("dialog", { className: "report" }, el("h2", {}, "Biên bản bàn giao ca"), el("p", {}, `Ca số ${s.id}, nhân viên ${s.full_name}`), el("p", {}, `${dateTime(s.opened_at)} đến ${dateTime(s.closed_at)}`),
    el("table", {}, el("tbody", {}, line("Tiền đầu ca", money(s.opening_cash)), line(`Hóa đơn đã thu (${s.bills})`, money(s.bill_total)), line(`Vé tháng đã bán (${s.passes})`, money(s.pass_total)),
      line("Tiền phải có", money(s.expected_cash)), line("Tiền đếm được", money(s.counted_cash)), line("Chênh lệch", gap(s)))),
    s.note ? el("p", {}, "Giải trình: " + s.note) : null, el("p", {}, `Trạng thái: ${states[s.status]}${s.reviewer ? `, bởi ${s.reviewer} lúc ${dateTime(s.reviewed_at)}` : ""}${s.review_note ? `. ${s.review_note}` : ""}`),
    el("div", { className: "signs" }, el("span", {}, "Người giao ca"), el("span", {}, "Người duyệt")),
    el("div", { className: "row no-print" }, el("button", { type: "button", onclick: () => dialog.close() }, "Đóng"), el("button", { type: "button", className: "primary", onclick: () => window.print() }, "In biên bản")));
  document.body.append(dialog); dialog.showModal(); dialog.addEventListener("close", () => dialog.remove());
}

async function run(work, done) { if (await work()) { toast(done); await refresh(); } }

const draw = onChange(({ data, me }) => {
  if (!me) return $("shiftBody").replaceChildren(loginPrompt("Đăng nhập để mở ca, chốt ca và xem đối soát."));
  const s = data.current, list = el("div");
  table(list, [
    { title: "Ca", value: r => `${r.id}, ${r.full_name}` }, { title: "Từ", value: r => dateTime(r.opened_at) }, { title: "Đến", value: r => dateTime(r.closed_at) },
    { title: "Phải có", num: true, value: r => money(r.expected_cash) }, { title: "Đếm được", num: true, value: r => r.counted_cash === null ? "" : money(r.counted_cash) },
    { title: "Đối soát", value: r => el("span", { className: "tag " + (r.difference === null ? "" : r.difference ? "no" : "ok") }, gap(r) || "Chưa chốt") },
    { title: "Trạng thái", value: r => states[r.status] },
    { title: "", value: r => el("div", { className: "bill-more" }, r.status === "open" ? null : el("button", { type: "button", className: "link", onclick: () => report(r) }, "Biên bản"),
      me.role === "Admin" && (r.status === "waiting" || r.status === "questioned") ? el("button", { type: "button", className: "link", onclick: () => run(() => review(r, true), "Đã duyệt ca.") }, "Duyệt") : null,
      me.role === "Admin" && r.status === "waiting" ? el("button", { type: "button", className: "link", onclick: () => run(() => review(r, false), "Đã gửi yêu cầu làm rõ.") }, "Yêu cầu làm rõ") : null) }
  ], data.list, "Chưa có ca nào.");
  $("shiftBody").replaceChildren(
    el("div", { className: "card shift-now" }, s ? el("h2", {}, `Ca số ${s.id}, mở lúc ${dateTime(s.opened_at)}`) : el("h2", {}, "Bạn chưa mở ca"),
      s ? pairs([["Tiền đầu ca", money(s.opening_cash)], [`Hóa đơn đã thu (${s.bills})`, money(s.bill_total)], [`Vé tháng đã bán (${s.passes})`, money(s.pass_total)], ["Trong két phải có", money(s.expected_cash), true]])
        : el("p", { className: "soft" }, "Mở ca trước khi thu tiền. Mọi hóa đơn bạn thu được ghi vào ca này để đối soát cuối ngày."),
      el("button", { type: "button", className: "primary", onclick: () => s ? run(() => closeShift(s), "Đã chốt ca, chờ quản trị viên duyệt.") : run(openShift, "Đã mở ca.") }, s ? "Chốt ca" : "Mở ca")),
    el("div", { className: "card after-lot" }, el("h2", {}, me.role === "Admin" ? "Tất cả các ca" : "Các ca của bạn"), list));
});

export async function refresh() {
  const data = user ? await api("shifts") : null;
  draw({ data, me: data && user });
}
export function start() { onShiftNeeded(openShift); }
