// Tua lại một ngày: dựng trạng thái bãi ở thời điểm bất kỳ rồi diễn lại từng lượt xe theo đúng thứ tự.
import { api } from "../api.js";
import { $, el, money, kindName } from "../ui.js";
import { W, H, render, motion, frameAt, applyEvent } from "../lot-scene.js";

const still = matchMedia("(prefers-reduced-motion: reduce)").matches;
const seconds = stamp => { const [h, m, s] = stamp.slice(11).split(":"); return h * 3600 + m * 60 + Number(s); };
const two = n => String(Math.floor(n)).padStart(2, "0");
const label = t => `${two(t / 3600)}:${two(t % 3600 / 60)}:${two(t % 60)}`;

let onSlots, context, ratio, data = null, events = [], from = 0, to = 1;
let now = 0, index = 0, slots = [], playing = false, speed = 1, current = null, last = 0, hold = 0, handle = 0;

/** Trạng thái sau khi áp dụng n sự kiện đầu tiên của ngày. */
export function stateAfter(initial, list, n) {
  return list.slice(0, n).reduce(apply, initial);
}
function apply(list, e) {
  if (e.direction !== "blocked" && e.direction !== "cleared") return applyEvent(list, e);
  return list.map(s => s.slot !== e.slot || s.state === "occupied" ? s : { ...s, state: e.direction === "blocked" ? "blocked" : "free" });
}
function describe(e) {
  if (e.direction === "blocked") return `Cảm biến báo ô ${e.slot} có vật cản`;
  if (e.direction === "cleared") return `Ô ${e.slot} hết vật cản`;
  if (!e.success) return `${e.license_plate || "Không rõ biển số"} bị từ chối: ${e.message}`;
  return e.direction === "entry" ? `${kindName(e.vehicle_type)} ${e.license_plate} vào ô ${e.slot}` : `${kindName(e.vehicle_type)} ${e.license_plate} ra khỏi ô ${e.slot}, phí ${money(e.fee)}`;
}

function draw(frame = null) {
  context.setTransform(ratio, 0, 0, ratio, 0, 0); render(context, slots, frame); onSlots(slots);
  $("replayClock").textContent = label(now);
  const seek = $("replaySeek");
  seek.value = Math.round((now - from) / (to - from) * 1000); seek.setAttribute("aria-valuetext", label(now));
}
function say(text) { if ($("replayMessage").textContent !== text) $("replayMessage").textContent = text; }

function goTo(t) {
  now = Math.max(from, Math.min(to, t)); current = null; hold = 0;
  index = events.filter(e => e.at <= now).length;
  slots = stateAfter(data.slots, events, index);
  say(index ? describe(events[index - 1]) : events.length ? "Đầu ngày, chưa có lượt nào." : "Ngày này không có lượt xe nào.");
  draw();
}

function setPlaying(next) {
  playing = next; $("replayPlay").textContent = playing ? "Tạm dừng" : now >= to ? "Phát lại" : "Phát";
  cancelAnimationFrame(handle);
  if (playing) { last = performance.now(); handle = requestAnimationFrame(tick); }
}

function tick(time) {
  const step = Math.min(100, time - last) * speed; last = time;
  if (current) {
    current.elapsed += step;
    if (current.elapsed >= current.motion.duration) { slots = apply(slots, events[index]); index++; current = null; draw(); }
    else draw(frameAt(current.motion, current.elapsed));
  } else if (hold > 0) hold -= step;
  else if (index < events.length) {
    const e = events[index];
    // Khoảng trống giữa hai lượt được nén còn tối đa 1,2 giây để không phải chờ.
    now = Math.min(e.at, now + (e.at - e.before) / 1200 * step + .001);
    if (now >= e.at) {
      say(describe(e));
      if (still || e.direction === "blocked" || e.direction === "cleared") { slots = apply(slots, e); index++; hold = 900; }
      else { if (e.success && e.direction === "exit") slots = applyEvent(slots, e); current = { motion: motion(e), elapsed: 0 }; }
    }
    draw(current && frameAt(current.motion, 0));
  } else { now = to; draw(); return setPlaying(false); }
  handle = requestAnimationFrame(tick);
}

async function load(day) {
  setPlaying(false); say("Đang tải…");
  try { data = await api("replay" + (day ? "?date=" + day : "")); } catch (error) { say(error.message); return; }
  events = data.events.map(e => ({ ...e, at: seconds(e.time) }));
  from = events.length ? Math.max(0, events[0].at - 60) : 0; to = events.length ? Math.min(86399, events.at(-1).at + 60) : 86399;
  events.forEach((e, i) => { e.before = i ? events[i - 1].at : from; });
  $("replayDay").replaceChildren(...(data.days.length ? data.days : [{ day: data.date, passes: 0 }]).map(d =>
    el("option", { value: d.day, selected: d.day === data.date }, `${d.day.slice(8)}/${d.day.slice(5, 7)}/${d.day.slice(0, 4)}, ${d.passes} lượt`)));
  $("replayMarks").replaceChildren(...events.map(e => {
    const mark = el("i", { className: !e.success ? "no" : e.direction === "entry" || e.direction === "exit" ? e.direction : "sensor" });
    mark.style.left = (e.at - from) / (to - from) * 100 + "%"; return mark;
  }));
  $("replayPlay").disabled = !events.length;
  goTo(from); setPlaying(false);
}

export function openReplay() { load(); }
export function closeReplay() { if (playing) setPlaying(false); }

export function startReplay(show) {
  onSlots = show;
  const canvas = $("replayCanvas");
  ratio = Math.min(devicePixelRatio || 1, 2); canvas.width = W * ratio; canvas.height = H * ratio; context = canvas.getContext("2d");
  $("replayPlay").addEventListener("click", () => { if (!playing && now >= to) goTo(from); setPlaying(!playing); });
  $("replaySeek").addEventListener("input", e => { if (!data) return; goTo(from + e.target.value / 1000 * (to - from)); if (!playing) setPlaying(false); });
  $("replayDay").addEventListener("change", e => load(e.target.value));
  document.querySelectorAll("[name=replaySpeed]").forEach(input => input.addEventListener("change", () => { speed = Number(input.value); }));
}
