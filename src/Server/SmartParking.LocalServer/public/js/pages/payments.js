import { api, user } from "../api.js";
import { refreshPrices } from "./pricing.js";
import { $, el, money, plate, dateTime, table, toast, confirmDialog, formDialog, onChange } from "../ui.js";

const admin = () => user?.role === "Admin";

async function collect(bill, button) {
  if (!await confirmDialog(`Đã thu ${money(bill.amount)}?`, `Xe ${bill.license_plate}, ô ${bill.slot_id}. Chỉ xác nhận sau khi đã nhận tiền.`, "Đã thu tiền")) return;
  button.disabled = true;
  try { await api(`payments/${bill.id}/confirm`, {}); toast(`Đã thu ${money(bill.amount)} của xe ${bill.license_plate}.`); await refresh(); }
  catch (error) { toast(error.message, "err"); button.disabled = false; }
}

const about = bill => `Xe ${bill.license_plate}, đang phải trả ${money(bill.amount)}.`;
const actions = {
  voucher: bill => formDialog({ title: "Dùng voucher", text: about(bill), action: "Áp dụng", fields: [{ name: "code", label: "Mã voucher", maxLength: 20, className: "upper" }],
    submit: data => api(`payments/${bill.id}/voucher`, data) }),
  discount: bill => formDialog({ title: "Miễn giảm", text: about(bill) + " Chỉ quản trị viên được miễn giảm.", action: "Giảm tiền",
    fields: [{ name: "amount", label: "Giảm bao nhiêu (₫)", type: "number", min: 1, max: bill.amount, step: 500, value: bill.amount }, { name: "reason", label: "Lý do", minLength: 5, maxLength: 200 }],
    submit: data => api(`payments/${bill.id}/discount`, data) }),
  cancel: bill => formDialog({ title: "Hủy hóa đơn", text: about(bill) + " Hủy rồi thì không thu lại được.", action: "Hủy hóa đơn", fields: [{ name: "reason", label: "Lý do", minLength: 5, maxLength: 200 }],
    submit: data => api(`payments/${bill.id}/cancel`, data) })
};
async function act(name, bill) {
  if (!await actions[name](bill)) return;
  toast({ voucher: "Đã áp dụng voucher.", discount: "Đã giảm tiền.", cancel: "Đã hủy hóa đơn." }[name]); await refresh();
}

const price = bill => el("strong", {}, bill.original_amount > bill.amount ? el("s", {}, money(bill.original_amount)) : null, money(bill.amount));

const drawBills = onChange(({ bills, isAdmin }) => {
  const pending = bills.filter(b => b.status === "Pending");
  $("pendingList").replaceChildren(...(pending.length ? pending.map(bill => {
    const button = el("button", { type: "button", className: "primary", onclick: () => collect(bill, button) }, "Đã thu tiền");
    const small = (name, text) => el("button", { type: "button", className: "link", onclick: () => act(name, bill) }, text);
    return el("div", { className: "bill" }, plate(bill.license_plate),
      el("div", {}, el("span", {}, "Ô " + bill.slot_id + (bill.voucher ? `, voucher ${bill.voucher}` : "")),
        el("div", { className: "bill-more" }, bill.voucher ? null : small("voucher", "Dùng voucher"), isAdmin ? small("discount", "Miễn giảm") : null, isAdmin ? small("cancel", "Hủy hóa đơn") : null)),
      price(bill), button);
  }) : [el("p", { className: "empty" }, "Không có hóa đơn nào đang chờ. Hóa đơn mới xuất hiện khi xe ra bãi.")]));
  table($("paidTable"), [
    { title: "Biển số", value: b => plate(b.license_plate) },
    { title: "Kết quả", value: b => el("span", { className: "tag " + (b.status === "Paid" ? "ok" : "no") }, b.status === "Paid" ? b.pass_id && !b.amount ? "Vé tháng" : "Đã thu" : "Đã hủy") },
    { title: "Lúc", value: b => dateTime(b.payment_time) },
    { title: "Ghi chú", value: b => [b.voucher && `Voucher ${b.voucher}`, b.reason, b.handled_by && `bởi ${b.handled_by}`].filter(Boolean).join(", ") },
    { title: "Số tiền", num: true, value: price }
  ], bills.filter(b => b.status !== "Pending"), "Chưa có hóa đơn nào được thu.");
});

const drawChart = onChange(days => {
  const top = Math.max(...days.map(d => d.revenue), 1);
  $("revenueChart").replaceChildren(
    el("div", { className: "bars" }, days.map((d, i) => {
      const bar = el("i"); bar.style.width = d.revenue / top * 100 + "%";
      return el("div", { title: `${d.visits} lượt xe vào` }, el("span", {}, i === days.length - 1 ? "Hôm nay" : d.day.slice(8) + "/" + d.day.slice(5, 7)), bar, el("span", {}, money(d.revenue)));
    })),
    el("p", { className: "bars-total" }, el("span", {}, "Tổng"), el("span", {}, money(days.reduce((sum, d) => sum + d.revenue, 0)))),
    el("p", { className: "soft" }, "Chưa gồm tiền bán vé tháng."));
});

const states = { active: "Đang dùng", stopped: "Đã ngừng", expired: "Hết hạn", empty: "Hết lượt" };
const drawVouchers = onChange(({ list, isAdmin }) => {
  const add = el("button", { type: "button", onclick: async () => {
    if (await formDialog({ title: "Tạo voucher", action: "Tạo voucher", fields: [
      { name: "code", label: "Mã", placeholder: "SIEUTHI-A", maxLength: 20, className: "upper" },
      { name: "kind", label: "Cách giảm", options: [["percent", "Phần trăm"], ["amount", "Số tiền (₫)"]] },
      { name: "value", label: "Mức giảm", type: "number", min: 1 }, { name: "max_uses", label: "Số lượt dùng", type: "number", min: 1, value: 100 },
      { name: "expires_on", label: "Dùng đến hết ngày", type: "date" }, { name: "note", label: "Ghi chú", required: false, maxLength: 80 }], submit: data => api("vouchers", data) })) { toast("Đã tạo voucher."); await refresh(); }
  } }, "Tạo voucher");
  $("voucherBox").replaceChildren(...(list === null ? [el("p", { className: "soft" }, "Đăng nhập để xem voucher.")] : [
    ...(list.length ? list.map(v => el("div", { className: "voucher" }, el("b", {}, v.code), el("span", {}, `Giảm ${v.kind === "percent" ? v.value + "%" : money(v.value)}`),
      el("small", {}, `Đã dùng ${v.used}/${v.max_uses}, đến ${v.expires_on.split("-").reverse().join("/")}`),
      isAdmin && (v.status === "active" || v.status === "stopped")
        ? el("button", { type: "button", className: "link", onclick: async () => { try { await api(`vouchers/${v.code}/active`, { active: v.status !== "active" }); await refresh(); } catch (e) { toast(e.message, "err"); } } }, v.status === "active" ? "Ngừng" : "Dùng lại")
        : el("small", {}, states[v.status]))) : [el("p", { className: "soft" }, "Chưa có voucher nào.")]),
    isAdmin ? add : null].filter(Boolean)));
});

export async function refresh() {
  const [bills, days] = await Promise.all([api("payments?limit=500"), api("report?days=7")]);
  drawBills({ bills, isAdmin: admin() }); drawChart(days); await refreshPrices();
  drawVouchers({ list: user ? await api("vouchers") : null, isAdmin: admin() });
}
