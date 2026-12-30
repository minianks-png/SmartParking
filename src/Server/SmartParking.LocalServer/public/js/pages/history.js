import { api, download } from "../api.js";
import { $, el, money, kindName, plate, dateTime, table, toast, onChange } from "../ui.js";

let rows = [];
const draw = onChange(({ list, filtered }) => table($("historyTable"), [
  { title: "Biển số", value: r => plate(r.license_plate) },
  { title: "Loại xe", value: r => kindName(r.vehicle_type) },
  { title: "Ô", value: r => r.slot_id },
  { title: "Vào", value: r => dateTime(r.entry_time) },
  { title: "Ra", value: r => dateTime(r.exit_time) },
  { title: "Phí", num: true, value: r => r.exit_time ? money(r.fee) : "" },
  { title: "Trạng thái", value: r => el("span", { className: "tag " + (r.exit_time ? "" : "ok") }, r.exit_time ? "Đã ra" : "Đang gửi") }
], list, filtered ? "Không có lượt gửi nào khớp. Thử biển số khác hoặc chọn Tất cả." : "Chưa có lượt gửi xe nào. Cho xe đầu tiên vào ở trang Bãi xe."));

function show() {
  const search = $("historySearch").value.trim().toUpperCase(), status = document.querySelector("[name=hf]:checked").value;
  draw({ filtered: Boolean(search || status), list: rows.filter(r => (!status || r.status === status) && (!search || `${r.license_plate} ${r.slot_id}`.includes(search))) });
}
export async function refresh() { rows = await api("sessions?limit=500"); show(); }
export function start() {
  $("exportExcel").addEventListener("click", async e => {
    e.target.disabled = true;
    try { await download("export/sessions.xlsx", `SmartParking-${new Date().toLocaleDateString("sv-SE")}.xlsx`); }
    catch (error) { toast(error.message, "err"); } finally { e.target.disabled = false; }
  });
  $("historySearch").addEventListener("input", show);
  document.querySelectorAll("[name=hf]").forEach(input => input.addEventListener("change", show));
}
