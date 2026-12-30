// Gọi REST API của server. Mã kết nối chỉ giữ trong phiên trình duyệt.
let key = "";
try { key = sessionStorage.getItem("sp-key") || ""; } catch { /* Trình duyệt chặn lưu trữ: nhập lại mã mỗi lần mở. */ }

export function setKey(value) {
  key = value.trim().toUpperCase();
  try { sessionStorage.setItem("sp-key", key); } catch { /* bỏ qua */ }
}

let session = "", askLogin = null, askShift = null;
export let user = null;
try { ({ session, user } = JSON.parse(sessionStorage.getItem("sp-login")) || { session: "", user: null }); } catch { /* chưa đăng nhập */ }
/** Trang chính đăng ký cách hỏi tài khoản; hàm trả về true khi đã đăng nhập xong. */
export function onLoginNeeded(ask) { askLogin = ask; }
/** Tương tự, nhưng hỏi mở ca khi thu tiền mà chưa có ca. */
export function onShiftNeeded(ask) { askShift = ask; }
function saveLogin(next) {
  session = next?.session || ""; user = next?.user || null;
  try { next ? sessionStorage.setItem("sp-login", JSON.stringify(next)) : sessionStorage.removeItem("sp-login"); } catch { /* bỏ qua */ }
}
export async function login(username, password) { saveLogin(await api("auth/login", { username, password })); }
export async function logout() { try { await api("auth/logout", {}); } finally { saveLogin(null); } }

export class ApiError extends Error {
  constructor(message, status, code) { super(message); this.status = status; this.code = code; }
}

/** Tải tệp từ server; không dùng thẻ liên kết được vì cần gửi kèm mã kết nối. */
export async function download(path, name) {
  const response = await fetch("/api/" + path, { headers: key ? { Authorization: "Bearer " + key } : {}, cache: "no-store" });
  if (!response.ok) throw new ApiError("Không tải được tệp. Thử lại sau.", response.status);
  const link = document.createElement("a");
  link.href = URL.createObjectURL(await response.blob()); link.download = name; link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 10000);
}

export async function api(path, body) {
  const headers = {};
  if (key) headers.Authorization = "Bearer " + key;
  if (session) headers["X-SmartParking-Session"] = session;
  if (body) headers["Content-Type"] = "application/json";
  let response;
  try {
    response = await fetch("/api/" + path, { method: body ? "POST" : "GET", headers, cache: "no-store", body: body && JSON.stringify(body) });
  } catch { throw new ApiError("Mất kết nối với server. Kiểm tra cửa sổ SmartParking Server trên máy chủ.", 0); }
  const data = await response.json();
  if (data.code === "login") {
    if (session) saveLogin(null);
    // Chỉ hỏi khi người dùng chủ động làm gì đó; trang tự làm mới thì không bật hộp đăng nhập liên tục.
    if (body && askLogin && await askLogin()) return api(path, body);
  }
  if (data.code === "shift" && body && askShift && await askShift()) return api(path, body);
  if (!response.ok) throw new ApiError(data.message || data.error || `Server trả về lỗi ${response.status}`, response.status, data.code);
  return data;
}

export const requestId = () => "web-" + Date.now().toString(36) + "-" + Math.random().toString(36).slice(2, 10);
