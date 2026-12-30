// Phần dùng chung cho hai trang của tài xế. Không dùng mã kết nối; mỗi đường dẫn chỉ xem được đúng một lượt.
export async function call(path, body) {
  let response;
  try { response = await fetch("/api/public/" + path, { method: body ? "POST" : "GET", cache: "no-store", headers: body ? { "Content-Type": "application/json" } : {}, body: body && JSON.stringify(body) }); }
  catch { throw Object.assign(new Error("Mất kết nối với bãi xe. Kiểm tra Wi-Fi rồi thử lại."), { offline: true }); }
  const data = await response.json();
  if (!response.ok) throw new Error(data.error || "Chưa thực hiện được. Thử lại sau.");
  return data;
}

/** Gọi lại đều đặn, dừng khi chuyển sang ứng dụng khác để đỡ hao pin. */
export function poll(work, ms) {
  const run = () => { if (!document.hidden) work(); };
  document.addEventListener("visibilitychange", run); run();
  return setInterval(run, ms);
}
