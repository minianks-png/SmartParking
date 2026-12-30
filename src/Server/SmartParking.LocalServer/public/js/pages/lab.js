import { api } from "../api.js";
import { $, el, kindName, plate, toast } from "../ui.js";
import { LotScene } from "../lot-scene.js";

const titles = { rush: "Giờ cao điểm", duplicate: "Gửi trùng", sensor: "Cảm biến treo", reconnect: "Rớt mạng giữa chừng" };
let scene, result = null;
const ms = value => value.toLocaleString("vi-VN", { maximumFractionDigits: 1 }) + " ms";

/** Diễn các xe được nhận trước, thêm hai xe bị từ chối để thấy barrier không mở. */
function animate() {
  if (!result) return;
  const accepted = [...new Map(result.shots.filter(s => s.success).map(s => [s.slot, s])).values()];
  const events = [...accepted, ...result.shots.filter(s => !s.success).slice(0, 2)];
  const start = result.slots;
  const end = start.map(slot => { const car = accepted.find(s => s.slot === slot.slot); return car ? { ...slot, state: "occupied", license_plate: car.license_plate } : slot; });
  scene.skip(); scene.slots = start; scene.update(end, events);
}

function show(form) {
  const r = result;
  $("labResult").hidden = false;
  $("labTitle").textContent = `${titles[r.scenario]}, ${r.total} yêu cầu`;
  $("labVerdict").textContent = r.passed ? "Đạt" : "Không đạt"; $("labVerdict").dataset.kind = r.passed ? "ok" : "err";
  $("labChecks").replaceChildren(...r.checks.map(c => el("li", { className: c.pass ? "ok" : "no" }, c.text)));
  const row = (name, value) => [el("dt", {}, name), el("dd", {}, value)];
  $("labNumbers").replaceChildren(...row("Được trả lời “thành công”", r.accepted), ...row("Bị từ chối", r.rejected), ...row("Lượt gửi trong database", r.sessions),
    ...row("Ô bị cấp trùng", r.double_booked), ...row("Độ trễ trung vị", ms(r.latency_ms.median)), ...row("95% yêu cầu dưới", ms(r.latency_ms.p95)), ...row("Chậm nhất", ms(r.latency_ms.max)), ...row("Xử lý xong tất cả", ms(r.wall_ms)));
  $("labShots").replaceChildren(...r.shots.map((s, i) => {
    const item = el("li", { className: s.success ? "ok" : "no", title: s.message }, plate(s.license_plate), el("b", {}, s.success ? s.slot : s.answered ? "Từ chối" : "Mất trả lời"), el("small", {}, `${kindName(s.vehicle_type)}, ${ms(s.latency_ms)}`));
    item.style.animationDelay = i * 25 + "ms"; return item;
  }));
  animate();
}

export function start() {
  scene = new LotScene($("labCanvas"), message => { $("labMessage").textContent = message; });
  scene.speed = 3;
  const form = $("labForm"), button = form.querySelector("button");
  form.elements.cars.addEventListener("input", e => { $("labCount").textContent = e.target.value; });
  $("labAgain").addEventListener("click", animate);
  form.addEventListener("submit", async e => {
    e.preventDefault(); button.disabled = true; button.textContent = "Đang chạy…";
    try { result = await api("lab/run", { scenario: form.elements.scenario.value, cars: Number(form.elements.cars.value) }); show(); }
    catch (error) { toast(error.message, "err"); }
    finally { button.disabled = false; button.textContent = "Chạy kiểm thử"; }
  });
}
export function enter() { scene.skip(); }
