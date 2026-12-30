import { api, requestId } from "../api.js";
import { $, el, money, kindName, plate, clock, dateTime, duration, toast, onChange } from "../ui.js";
import { showQr } from "./customers.js";
import { startReplay, openReplay, closeReplay } from "./replay.js";
import { LotScene, bay, W, H } from "../lot-scene.js";

let replaying = false, scene, cursor = null, slots = [], selected = null, sending = false;

function say(message, kind = "") { $("lotMessage").textContent = message; $("lotMessage").dataset.kind = kind; }

async function pass(direction, plateText, kind) {
  if (sending || !plateText.trim()) return;
  sending = true; lockForms();
  const body = { requestId: requestId(), licensePlate: plateText.trim().toUpperCase() };
  if (kind) body.vehicleType = kind;
  say("Đang gửi yêu cầu…");
  try {
    const result = await api(($("viaMqtt").checked ? "simulator/" : "parking/") + direction, body);
    say(result.message, "ok");
    $(direction === "entry" ? "entryForm" : "exitForm").reset();
    if (direction === "entry") { toast(`Xe ${result.licensePlate} vào ô ${result.slot}. Chọn ô đó để hiện vé QR.`); }
    if (direction === "exit" && result.paymentStatus === "Paid") { selected = null; scene.select(null); toast(`Xe ${result.licensePlate} có vé tháng, không thu phí.`); }
    else if (direction === "exit") { selected = null; scene.select(null); toast(`Thu ${money(result.fee)} của xe ${result.licensePlate}, rồi xác nhận ở trang Thanh toán.`); }
  } catch (error) { say(error.message, "err"); }
  finally { sending = false; lockForms(); }
  await refresh();
}

function lockForms() { document.querySelectorAll(".booth button").forEach(b => { b.disabled = sending; }); }

function select(id) {
  selected = selected === id ? null : id;
  const slot = slots.find(s => s.slot === selected);
  if (slot?.state === "free") {
    // Server tự cấp ô nhỏ nhất còn trống, nên chọn ô trống chỉ điền giúp loại xe.
    document.querySelector(`#entryForm input[value=${slot.vehicle_type}]`).checked = true;
    $("entryForm").elements.plate.focus();
    say(`${slot.slot} còn trống, dành cho ${kindName(slot.vehicle_type).toLowerCase()}. Server sẽ cấp ô trống đầu tiên của khu.`);
  }
  if (slot?.state === "reserved") say(`${slot.slot} đang giữ cho xe ${slot.reserved_plate} đến ${clock(slot.reserved_until)}. Quá giờ sẽ tự nhả.`);
  if (slot?.state === "blocked") say(slot.sensor_silent ? `Cảm biến ô ${slot.slot} báo có vật cản rồi im lặng từ ${clock(slot.sensor_time)}. Ô được giữ lại cho đến khi có người kiểm tra.` : `Cảm biến báo ô ${slot.slot} có vật cản.`, "err");
  scene.select(selected); drawBays(slots); drawTicket();
}

function drawBays(list) {
  const buttons = $("bays");
  if (!buttons.children.length) for (const slot of list) {
    const b = bay(slot.slot), percent = (value, total) => value / total * 100 + "%";
    const button = el("button", { type: "button", onclick: () => select(slot.slot) });
    Object.assign(button.style, { left: percent(b.x, W), top: percent(b.y, H), width: percent(b.w, W), height: percent(b.h, H) });
    buttons.append(button);
  }
  list.forEach((slot, i) => {
    const state = slot.state === "occupied" ? `đang gửi xe ${slot.license_plate}` : slot.state === "blocked" ? slot.sensor_silent ? "cảm biến báo có vật cản rồi mất tín hiệu" : "cảm biến báo có vật cản" : slot.state === "reserved" ? `đang giữ cho xe ${slot.reserved_plate}` : "còn trống";
    buttons.children[i].setAttribute("aria-label", `Ô ${slot.slot}, ${kindName(slot.vehicle_type)}, ${state}`);
    buttons.children[i].setAttribute("aria-pressed", String(slot.slot === selected));
  });
}

function drawTicket() {
  const slot = slots.find(s => s.slot === selected), state = slot?.state;
  $("ticket").hidden = state !== "occupied" && state !== "blocked";
  // Chỉ dựng lại khi nội dung đổi, để nút không bị thay ngay lúc người dùng đang bấm.
  drawCard(state === "occupied" ? { kind: "parked", slot: slot.slot, id: slot.session_id, plate: slot.license_plate, entry: slot.entry_time, time: duration(slot.entry_time, slot.now), fee: slot.fee_now, pass: slot.has_pass, pickup: slot.pickup_at, sending }
    : state === "blocked" ? { kind: "blocked", slot: slot.slot, silent: slot.sensor_silent, time: slot.sensor_time } : null);
}

const drawCard = onChange(card => { if (card) (card.kind === "parked" ? parkedCard : blockedCard)(card); });

function parkedCard(car) {
  const line = (name, value) => [el("dt", {}, name), el("dd", {}, value)];
  $("ticket").replaceChildren(
    el("div", { className: "ticket-top" }, el("div", {}, el("small", {}, "Ô đỗ"), el("b", {}, car.slot)), el("div", {}, el("small", {}, "Biển số"), el("b", {}, car.plate))),
    el("dl", {}, line("Vào lúc", dateTime(car.entry)), line("Đã gửi", car.time), car.pass ? line("Vé tháng", "Có") : [], car.pickup ? line("Báo lấy xe", clock(car.pickup)) : []),
    el("div", { className: "ticket-pay" }, el("div", {}, el("strong", {}, money(car.fee)), el("small", {}, "nếu ra bây giờ")),
      el("button", { type: "button", className: "primary", disabled: car.sending, onclick: () => pass("exit", car.plate) }, "Cho xe này ra")),
    el("button", { type: "button", className: "wide ticket-qr", onclick: () => showQr(`sessions/${car.id}/ticket`, `Vé của xe ${car.plate}`, "Tài xế quét để xem vị trí, thời gian gửi và phí tạm tính.") }, "Hiện vé QR cho tài xế"));
}

const blockedCard = slot => $("ticket").replaceChildren(
  el("h2", {}, `Ô ${slot.slot} có vật cản`),
  el("p", { className: "blocked-note" }, slot.silent ? `Cảm biến không gửi tin từ ${dateTime(slot.time)}. Hãy ra kiểm tra trước khi mở lại ô.` : `Cảm biến báo lúc ${dateTime(slot.time)}.`),
  el("button", { type: "button", className: "wide", onclick: async e => {
    e.target.disabled = true;
    try { await api(`sensors/${slot.slot}/clear`, {}); say(`Đã mở lại ô ${slot.slot}.`, "ok"); selected = null; scene.select(null); await refresh(); }
    catch (error) { say(error.message, "err"); e.target.disabled = false; }
  } }, "Đã kiểm tra, ô đang trống"));

const drawRecent = onChange(items => $("recent").replaceChildren(...(items.length ? items.map(item => el("li", {},
  el("time", {}, clock(item.time)), plate(item.license_plate),
  el("span", { className: "tag " + (item.success ? "ok" : "no") }, item.success ? (item.direction === "entry" ? "Đã vào" : "Đã ra") : "Từ chối"),
  el("small", {}, item.message), el("small", {}, item.source === "MQTT" ? "Qua MQTT" : "Qua REST"))) : [el("li", {}, "Chưa có xe nào qua cổng.")])));

export async function refresh() {
  const data = await api("traffic?limit=100" + (cursor === null ? "" : "&after=" + cursor));
  cursor = data.cursor;
  slots = data.slots.map(s => ({ ...s, now: data.time, ...(s.state === "reserved" ? hold(s, data.time) : {}) }));
  if (!replaying) drawSign(slots);
  scene.update(slots, data.reset ? [] : data.events);
  drawBays(slots); drawTicket(); drawRecent(data.history);
  const parked = slots.filter(s => s.license_plate);
  if ($("parkedPlates").children.length !== parked.length || parked.some((s, i) => $("parkedPlates").children[i].value !== s.license_plate))
    $("parkedPlates").replaceChildren(...parked.map(s => el("option", { value: s.license_plate, label: s.slot })));
}

const at = stamp => new Date(stamp.replace(" ", "T")).getTime();
const hold = (s, now) => ({ hold_left: Math.max(0, (at(s.reserved_until) - at(now)) / 1000), hold_total: (at(s.reserved_until) - at(s.reserved_at)) / 1000 });

function drawSign(list) {
  for (const [id, kind] of [["freeMoto", "Motorcycle"], ["freeCar", "Car"]]) {
    const free = list.filter(s => s.vehicle_type === kind && s.state === "free").length;
    $(id).textContent = free; $(id).classList.toggle("full", free === 0);
  }
}

function setMode(replay) {
  replaying = replay;
  $("bai-xe").classList.toggle("replaying", replay);
  $("lotCanvas").hidden = $("bays").hidden = $("liveBar").hidden = replay;
  $("replayCanvas").hidden = $("replayBar").hidden = !replay;
  if (replay) openReplay(); else { closeReplay(); scene.skip(); drawSign(slots); }
}

export function start() {
  startReplay(drawSign);
  document.querySelectorAll("[name=lotMode]").forEach(input => input.addEventListener("change", () => setMode(input.value === "replay")));
  scene = new LotScene($("lotCanvas"), message => say(message));
  $("entryForm").addEventListener("submit", e => { e.preventDefault(); const f = e.target.elements; pass("entry", f.plate.value, f.kind.value); });
  $("exitForm").addEventListener("submit", e => { e.preventDefault(); pass("exit", e.target.elements.plate.value); });
  $("lotSpeed").addEventListener("change", e => { scene.speed = Number(e.target.value); });
  $("lotSkip").addEventListener("click", () => { scene.skip(); say("Đang hiển thị trạng thái mới nhất."); });
}

/** Khi quay lại trang, hiện trạng thái hiện tại thay vì diễn lại các lượt đã qua. */
export function enter() { cursor = null; scene.skip(); }
