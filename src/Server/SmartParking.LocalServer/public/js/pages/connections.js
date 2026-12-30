import { api } from "../api.js";
import { $, el, clock, table, onChange } from "../ui.js";

let messages = [];
const isApp = c => c.role === "DesktopApp", isDevice = c => c.role === "IoT Simulator";
const where = list => list.map(c => c.address === "127.0.0.1" ? "máy chủ" : c.address).join(", ");

const drawDiagram = onChange(({ clients, lan }) => {
  const node = (title, list, idle) => el("div", { className: "node" + (list.length ? " on" : "") }, el("h3", {}, title),
    el("p", {}, list.length ? `Đang kết nối từ ${where(list)}` : idle));
  const wire = (on, ...labels) => el("div", { className: "wire" + (on ? " on" : "") }, labels[0], el("i"), labels[1]);
  const devices = clients.filter(isDevice), apps = clients.filter(isApp);
  $("diagram").replaceChildren(
    el("div", { className: "col" }, node("IoT Simulator ở cổng", devices, "Chưa kết nối. Mở bằng scripts\\iot.bat")),
    wire(devices.length, "MQTT", "yêu cầu, kết quả"),
    el("div", { className: "node server on" }, el("h3", {}, "Server SmartParking"), el("p", {}, "MQTT broker, REST API, dữ liệu SQLite"), el("p", {}, lan.enabled ? "Cho phép máy khác kết nối" : "Chỉ dùng trên máy này")),
    wire(true, "REST API", "thông báo MQTT"),
    el("div", { className: "col" }, node("DesktopApp", apps, "Chưa kết nối. Mở bằng scripts\\desktop.bat"),
      el("div", { className: "node on" }, el("h3", {}, "Trang web này"), el("p", {}, "Đang kết nối"))));
});

const drawLan = onChange(lan => {
  const port = lan.http_port === 80 ? "" : ":" + lan.http_port;
  $("lanCard").replaceChildren(el("h2", {}, "Mời máy khác vào"), ...(lan.enabled ? [
    el("dl", {}, el("dt", {}, "Địa chỉ máy chủ"), el("dd", {}, lan.addresses[0] || "Chưa có mạng"),
      el("dt", {}, "Mở trên điện thoại"), el("dd", {}, lan.addresses[0] ? `${lan.addresses[0]}${port}` : "Chưa có mạng"),
      ...(lan.pairing_key ? [el("dt", {}, "Mã kết nối"), el("dd", {}, lan.pairing_key)] : [])),
    el("p", {}, "Máy khác phải cùng mạng với máy chủ." + (lan.addresses.length > 1 ? ` Nếu không vào được, thử ${lan.addresses.slice(1).join(" hoặc ")}.` : ""))
  ] : [el("p", {}, "Server đang chạy cho một máy. Đóng cửa sổ SmartParking Server rồi mở ", el("code", {}, "2_MAY_CHU_LAN.bat"), " để cho máy khác kết nối.")]));
});

/** Ghép các bản tin thật của lượt gần nhất: yêu cầu, kết quả, thông báo. */
function lastPass(trace) {
  const index = trace.findIndex(m => m.event === "rx" && /gate\/(entry|exit)\/request$/.test(m.topic));
  if (index < 0) return [];
  const request = trace[index], entry = request.topic.includes("/entry/");
  let data = {}, result = {};
  try { data = JSON.parse(request.payload); } catch { /* payload hỏng vẫn hiện bước đầu */ }
  // Result được phát trong lúc xử lý request nên có thể nằm trước hoặc sau request trong nhật ký.
  const reply = trace.find(m => { try { return m.event === "tx" && m.topic.endsWith("/result") && (result = JSON.parse(m.payload)).requestId === data.requestId; } catch { return false; } });
  const steps = [[request, `${/Web/.test(request.client) ? "Trang web" : "Thiết bị ở cổng"} gửi yêu cầu xe ${entry ? "vào" : "ra"}`, `${data.licensePlate || "Không rõ biển số"}, topic ${request.topic}`]];
  if (reply) {
    steps.push([reply, result.success ? (entry ? `Server cấp ô ${result.slot}` : `Server đóng phiên ở ô ${result.slot}`) : "Server từ chối", result.message]);
    const notice = trace.slice(0, trace.indexOf(reply)).reverse().find(m => m.event === "tx" && m.topic.endsWith("data/changed"));
    if (result.success && notice) steps.push([notice, "Server báo dữ liệu thay đổi", `Gửi đến ${notice.delivered} ứng dụng đang nghe topic ${notice.topic}`]);
  }
  return steps;
}

const drawTrace = onChange(trace => {
  const steps = lastPass(trace);
  $("trace").replaceChildren(...(steps.length ? steps.map(([m, title, detail]) => el("li", {}, el("h3", {}, title, el("time", {}, clock(m.time))), el("p", {}, detail)))
    : [el("li", { className: "empty" }, "Chưa có lượt nào qua MQTT. Cho một xe vào ở trang Bãi xe để xem từng bước.")]));
});

const drawMessages = onChange(list => table($("mqttTable"), [
  { title: "Lúc", value: m => clock(m.time) },
  { title: "Loại", value: m => ({ rx: "Nhận", tx: "Phát", connect: "Kết nối", disconnect: "Ngắt", subscribe: "Đăng ký", unsubscribe: "Hủy đăng ký" })[m.event] + (m.outcome === "rejected" ? ", bị từ chối" : "") },
  { title: "Thiết bị", value: m => m.client }, { title: "Topic", value: m => m.topic }, { title: "Nội dung", value: m => m.payload }
], list, "Không có bản tin nào khớp."));
function showMessages() {
  const search = $("mqttSearch").value.trim().toLowerCase();
  drawMessages(messages.filter(m => `${m.topic} ${m.client}`.toLowerCase().includes(search)).slice(0, 100));
}

const drawClients = onChange(clients => table($("clientTable"), [
  { title: "Ứng dụng", value: c => c.role }, { title: "Máy", value: c => c.address === "127.0.0.1" ? "Máy chủ" : c.address },
  { title: "Kết nối lúc", value: c => clock(c.connected_at) }, { title: "Đang nghe", value: c => c.subscriptions.length + " topic" }
], clients, "Chưa có thiết bị MQTT nào. Trang web dùng REST nên không nằm trong danh sách này."));

export async function refresh() {
  const [mqtt, lan] = await Promise.all([api("mqtt?limit=300"), api("lan")]);
  messages = mqtt.trace;
  drawDiagram({ clients: mqtt.clients.map(({ role, address }) => ({ role, address })), lan }); drawLan(lan); drawTrace(mqtt.trace); showMessages();
  drawClients(mqtt.clients.map(({ last_seen, ...client }) => client));
}
export function start() { $("mqttSearch").addEventListener("input", showMessages); }
