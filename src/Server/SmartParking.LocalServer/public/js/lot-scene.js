// Vẽ bãi xe và diễn lại các lượt qua cổng mà server đã ghi nhận. Tệp này không thay đổi dữ liệu.
export const W = 1100, H = 560;
const Y = 280, ENTRY = 122, EXIT = 978;
const IDS = ["A01", "A02", "A03", "A04", "B01", "B02", "B03", "B04"];
export const positions = Object.fromEntries(IDS.map((id, i) => [id, {
  x: 286 + (i % 4) * 176, y: i < 4 ? 112 : 448, angle: i < 4 ? -Math.PI / 2 : Math.PI / 2,
  kind: i < 4 ? "Motorcycle" : "Car", top: i < 4
}]));
export const bay = id => ({ x: positions[id].x - 82, y: positions[id].top ? 14 : 362, w: 164, h: 184 });
export const defaultSlots = () => IDS.map(slot => ({ slot, vehicle_type: positions[slot].kind, state: "unknown", license_plate: null }));

const FONT = "'Be Vietnam Pro', 'Segoe UI', sans-serif", INK = "#143447", BODY = "#2fb3a6", SOFT = "#566d7f";
function box(c, x, y, w, h, color, r = 4) { c.fillStyle = color; c.beginPath(); c.roundRect(x, y, w, h, r); c.fill(); }
function text(c, value, x, y, size, color = INK, weight = 500) {
  c.font = `${weight} ${size}px ${FONT}`; c.textAlign = "center"; c.textBaseline = "middle"; c.fillStyle = color; c.fillText(String(value), x, y);
}
function shape(c, color, points) { // Đa giác trơn, dùng cho kính xe.
  c.fillStyle = color; c.beginPath(); points.forEach(([x, y], i) => i ? c.lineTo(x, y) : c.moveTo(x, y)); c.closePath(); c.fill();
}
function plate(c, value, x, y) {
  c.font = `700 14px ${FONT}`;
  const label = value.length > 13 ? value.slice(0, 12) + "…" : value, w = c.measureText(label).width + 18;
  box(c, x - w / 2, y - 12, w, 24, INK, 8); box(c, x - w / 2 + 1.5, y - 10.5, w - 3, 21, "#fff", 6.5);
  text(c, label, x, y + 1, 14, INK, 700);
}
/** Xe nhìn từ trên xuống, đầu xe quay về bên phải khi angle = 0. */
function vehicle(c, x, y, angle, kind) {
  c.save(); c.translate(x, y); c.rotate(angle);
  if (kind === "Motorcycle") {
    box(c, -46, -4.5, 24, 9, "#1c2f3a", 4.5); box(c, 24, -4.5, 24, 9, "#1c2f3a", 4.5);
    box(c, -32, -11, 58, 22, BODY, 11); box(c, -27, -8, 32, 16, INK, 8);
    box(c, 15, -21, 6, 42, INK, 3); box(c, 24, -6, 7, 12, "#fff", 3); box(c, -35, -5, 5, 10, "#e0483a", 2);
  } else {
    box(c, 16, -31, 6, 62, "#1f8d83", 3);
    box(c, -58, -27, 116, 54, BODY, 17);
    shape(c, INK, [[8, -19], [27, -22], [31, 0], [27, 22], [8, 19]]);
    shape(c, INK, [[-30, -18], [-43, -20], [-46, 0], [-43, 20], [-30, 18]]);
    shape(c, INK, [[-25, -20], [3, -20], [18, -24], [-32, -24]]); shape(c, INK, [[-25, 20], [3, 20], [18, 24], [-32, 24]]);
    box(c, 50, -23, 7, 11, "#fff", 3); box(c, 50, 12, 7, 11, "#fff", 3); box(c, -58, -22, 5, 11, "#e0483a", 2); box(c, -58, 11, 5, 11, "#e0483a", 2);
  }
  c.restore();
}
function gate(c, x, mode, label) {
  const open = mode === "open", denied = mode === "denied";
  text(c, label, x, 138, 16, INK, 600);
  box(c, x - 42, 154, 84, 28, open ? "#bdeedd" : denied ? "#fbe6e7" : "#edf2f5", 14);
  text(c, open ? "Mở" : denied ? "Từ chối" : "Đóng", x, 169, 14, denied ? "#b83b41" : INK, 600);
  c.save(); c.translate(x, 214); c.rotate(open ? 0 : Math.PI / 2);
  box(c, 0, -5, 132, 10, INK, 5); for (let i = 22; i < 124; i += 26) box(c, i, -5, 12, 10, BODY, 0);
  c.restore(); c.beginPath(); c.arc(x, 214, 13, 0, 7); c.fillStyle = INK; c.fill(); c.beginPath(); c.arc(x, 214, 5, 0, 7); c.fillStyle = BODY; c.fill();
}

export function render(c, slots, frame = null, selected = null) {
  c.fillStyle = "#fff"; c.fillRect(0, 0, W, H);
  box(c, 0, 214, W, 132, "#e6edf1", 0);
  for (let x = 206; x < 910; x += 44) box(c, x, Y - 2, 24, 4, "#b9c8d1", 2);
  for (const x of [372, 545, 718]) { // Mũi tên: xe chỉ đi một chiều.
    box(c, x - 20, Y - 12, 44, 24, "#e6edf1", 0);
    c.strokeStyle = "#8ba0ad"; c.lineWidth = 4; c.lineCap = c.lineJoin = "round"; c.beginPath(); c.moveTo(x - 5, Y - 9); c.lineTo(x + 6, Y); c.lineTo(x - 5, Y + 9); c.stroke();
  }
  for (const id of IDS) {
    const p = positions[id], b = bay(id), slot = slots.find(s => s.slot === id) || {}, state = slot.state, on = id === selected;
    c.beginPath(); c.roundRect(b.x, b.y, b.w, b.h, 20); c.fillStyle = on ? "#e2f5f1" : state === "occupied" ? "#fdf1f1" : state === "free" ? "#f1faf6" : state === "reserved" ? "#fffaeb" : "#fff"; c.fill();
    c.lineWidth = on ? 3 : 1.5; c.strokeStyle = on ? "#087e79" : state === "occupied" ? "#edc3c6" : state === "free" ? "#a9d9c6" : state === "reserved" ? "#f0cd83" : "#d5dfe6"; c.stroke();
    if (state === "occupied") {
      vehicle(c, p.x + 24, p.y + (p.top ? -14 : 14), p.angle, p.kind);
      text(c, id, b.x + 32, p.y + (p.top ? -14 : 14), 19, INK, 600);
      plate(c, slot.license_plate || "Có xe", p.x, p.top ? b.y + b.h - 18 : b.y + 18);
    } else if (state === "reserved") { // Vòng đếm ngược: phần tô còn lại là thời gian giữ chỗ còn lại.
      const left = Math.max(0, slot.hold_left || 0), y = p.y + (p.top ? -12 : 12);
      c.lineWidth = 7; c.lineCap = "round"; c.strokeStyle = "#f3e3bd"; c.beginPath(); c.arc(p.x + 28, y, 38, 0, Math.PI * 2); c.stroke();
      if (left > 0) { c.strokeStyle = "#d99a24"; c.beginPath(); c.arc(p.x + 28, y, 38, -Math.PI / 2, -Math.PI / 2 + Math.PI * 2 * Math.min(1, left / (slot.hold_total || 900))); c.stroke(); }
      text(c, `${Math.floor(left / 60)}:${String(Math.floor(left % 60)).padStart(2, "0")}`, p.x + 28, y + 1, 19, INK, 700);
      text(c, id, b.x + 32, y - 9, 19, INK, 600); text(c, "Giữ chỗ", b.x + 36, y + 13, 13, "#7a4d05", 600);
      plate(c, slot.reserved_plate || "", p.x, p.top ? b.y + b.h - 18 : b.y + 18);
    } else {
      text(c, id, p.x, p.y - 11, 22, INK, 600);
      text(c, state === "free" ? "Trống" : state === "blocked" ? "Có vật cản" : "Đang tải", p.x, p.y + 16, 15, state === "blocked" ? "#b83b41" : state === "free" ? "#137356" : SOFT);
    }
  }
  if (frame) {
    c.beginPath(); c.setLineDash([2, 12]); c.lineWidth = 5; c.lineCap = "round"; c.strokeStyle = frame.success ? INK : "#b83b41";
    frame.path.forEach(([x, y], i) => i ? c.lineTo(x, y) : c.moveTo(x, y)); c.stroke(); c.setLineDash([]);
  }
  gate(c, ENTRY, frame?.entryGate || "closed", "Cổng vào");
  gate(c, EXIT, frame?.exitGate || "closed", "Cổng ra");
  if (frame) {
    vehicle(c, frame.x, frame.y, frame.angle, frame.kind);
    if (frame.plate) plate(c, frame.plate, Math.max(62, Math.min(W - 62, frame.x)), frame.y + 46);
  }
}

export function motion(event){
  const entry=event.direction==="entry",p=positions[event.slot],approved=Boolean(event.success);
  const kind=event.vehicle_type||(p?.kind)||"Car",segments=[];
  const start=entry?[18,Y]:p&&approved?[p.x+24,p.y+(p.top?-14:14)]:[785,Y];
  let point=start,angle=entry?0:p&&approved?p.angle:0;
  function go(x,y,ms,phase="closed",message="",reverse=false){
    const dx=x-point[0],dy=y-point[1];const endAngle=dx||dy?Math.atan2(dy,dx)+(reverse?Math.PI:0):angle;
    segments.push({a:point,b:[x,y],ms,phase,message,fromAngle:angle,angle:endAngle});point=[x,y];angle=endAngle;
  }
  if(entry){
    go(ENTRY-54,Y,650,"closed","Xe đến cổng vào");
    if(approved&&p){
      go(ENTRY-54,Y,430,"open","Server chấp nhận, barrier mở");
      go(ENTRY+62,Y,900,"open","Xe qua cổng vào");
      go(p.x+24,Y,Math.max(600,Math.abs(p.x-ENTRY-62)*3),"closed","Xe đến ô "+event.slot);
      go(p.x+24,p.y+(p.top?-14:14),1050,"closed","Xe đỗ tại "+event.slot);
    }else{
      go(ENTRY-54,Y,1150,"denied","Bị từ chối, barrier đóng");
      go(12,Y,780,"denied","Xe rời cổng vào",true);
    }
  }else{
    if(approved&&p){
      go(p.x+24,Y,1050,"closed","Xe lùi khỏi ô "+event.slot,true);
      go(EXIT-65,Y,Math.max(800,Math.abs(EXIT-65-p.x)*3),"closed","Xe đến cổng ra");
      go(EXIT-65,Y,430,"open","Server chấp nhận, barrier mở");
      go(1090,Y,1100,"open","Xe qua cổng ra");
    }else{
      go(EXIT-65,Y,750,"closed","Xe đến cổng ra");
      go(EXIT-65,Y,1200,"denied","Bị từ chối, barrier đóng");
      go(785,Y,800,"denied","Xe lùi khỏi cổng ra",true);
    }
  }
  return {event,kind,approved,segments,duration:segments.reduce((sum,s)=>sum+s.ms,0),path:[start,...segments.map(s=>s.b)]};
}
export function frameAt(m,elapsed){
  let t=Math.min(Math.max(0,elapsed),Math.max(0,m.duration-.001)),seg=m.segments[m.segments.length-1];
  for(const s of m.segments){seg=s;if(t<s.ms)break;t-=s.ms}
  const k=Math.max(0,Math.min(1,t/seg.ms)),e=m.event,entry=e.direction==="entry";
  const turn=Math.min(1,k*5),delta=Math.atan2(Math.sin(seg.angle-seg.fromAngle),Math.cos(seg.angle-seg.fromAngle));
  return {x:seg.a[0]+(seg.b[0]-seg.a[0])*k,y:seg.a[1]+(seg.b[1]-seg.a[1])*k,angle:seg.fromAngle+delta*turn,
    kind:m.kind,plate:e.license_plate,success:m.approved,path:m.path,message:seg.message,
    entryGate:entry?seg.phase:"closed",exitGate:entry?"closed":seg.phase,alpha:1};
}
export function applyEvent(slots,e){
  if(!e.success||!positions[e.slot])return slots;
  return slots.map(s=>s.slot!==e.slot?s:{...s,state:e.direction==="entry"?"occupied":"free",license_plate:e.direction==="entry"?e.license_plate:null,session_id:e.direction==="entry"?e.session_id:null})
}

/** Phát lần lượt các sự kiện trên canvas; tôn trọng cài đặt giảm chuyển động của máy. */
export class LotScene {
  constructor(canvas, onMessage) {
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = W * ratio; canvas.height = H * ratio;
    this.context = canvas.getContext("2d"); this.ratio = ratio; this.onMessage = onMessage;
    this.slots = defaultSlots(); this.latest = this.slots; this.queue = []; this.current = null; this.speed = 1; this.handle = 0; this.selected = null;
    this.still = matchMedia("(prefers-reduced-motion: reduce)").matches;
    this.draw(); document.fonts?.ready.then(() => { if (!this.current) this.draw(); });
  }
  draw(frame = null) { this.context.setTransform(this.ratio, 0, 0, this.ratio, 0, 0); render(this.context, this.slots, frame, this.selected); }
  select(id) { this.selected = id; if (!this.current) this.draw(); }
  update(slots, events = []) {
    this.latest = slots;
    this.queue.push(...events);
    if (this.still || this.queue.length > 12) return this.skip(); // Quá nhiều lượt dồn lại: hiện ngay kết quả.
    if (!this.current && !this.queue.length) { this.slots = slots; this.draw(); }
    else if (!this.handle) { this.last = performance.now(); this.handle = requestAnimationFrame(t => this.tick(t)); }
  }
  skip() { cancelAnimationFrame(this.handle); this.handle = 0; this.queue = []; this.current = null; this.slots = this.latest; this.draw(); }
  tick(now) {
    if (!this.current) {
      const event = this.queue.shift();
      if (event.success && event.direction === "exit") this.slots = applyEvent(this.slots, event);
      this.current = { motion: motion(event), elapsed: 0 };
    }
    this.current.elapsed += Math.min(150, now - this.last) * this.speed; this.last = now;
    const { motion: m, elapsed } = this.current;
    if (elapsed >= m.duration) {
      this.slots = applyEvent(this.slots, m.event); this.current = null;
      if (!this.queue.length) this.slots = this.latest;
      this.draw();
    } else { const frame = frameAt(m, elapsed); this.draw(frame); this.onMessage(frame.message); }
    this.handle = this.current || this.queue.length ? requestAnimationFrame(t => this.tick(t)) : 0;
  }
}
