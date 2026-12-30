// Các hàm dựng giao diện dùng chung. Dữ liệu luôn được gán bằng textContent nên không thể chèn HTML.
export const $ = id => document.getElementById(id);

export function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [name, value] of Object.entries(props)) {
    if (name.startsWith("on")) node.addEventListener(name.slice(2), value);
    else if (name in node && name !== "style") node[name] = value;
    else node.setAttribute(name, value);
  }
  node.append(...children.flat().filter(c => c != null));
  return node;
}

export const money = value => Number(value || 0).toLocaleString("vi-VN") + " ₫";
export const kindName = kind => ({ Car: "Ô tô", Motorcycle: "Xe máy" })[kind] || "Chưa rõ";
export const plate = value => el("span", { className: "plate" }, value || "Không rõ");
const date = stamp => new Date(stamp.replace(" ", "T"));
export const clock = stamp => stamp ? date(stamp).toLocaleTimeString("vi-VN") : "";
export const dateTime = stamp => stamp ? date(stamp).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit", year: "numeric" }) : "";

/** Khoảng thời gian; mốc kết thúc lấy từ server để không lệ thuộc đồng hồ máy đang xem. */
export function duration(from, to) {
  const minutes = Math.max(0, Math.floor((date(to) - date(from)) / 60000));
  const days = Math.floor(minutes / 1440), hours = Math.floor(minutes % 1440 / 60);
  return [days && `${days} ngày`, hours && `${hours} giờ`, `${minutes % 60} phút`].filter(Boolean).slice(0, 2).join(" ");
}

export function table(target, columns, rows, emptyText) {
  if (!rows.length) return target.replaceChildren(el("p", { className: "empty" }, emptyText));
  const cell = (tag, column, content) => el(tag, { className: column.num ? "num" : "" }, content);
  target.replaceChildren(el("div", { className: "table-wrap" }, el("table", {},
    el("thead", {}, el("tr", {}, columns.map(c => cell("th", c, c.title)))),
    el("tbody", {}, rows.map(row => el("tr", {}, columns.map(c => cell("td", c, c.value(row) ?? ""))))))));
}

let toastTimer;
export function toast(message, kind = "ok") {
  const box = $("toast");
  box.textContent = message; box.dataset.kind = kind; box.hidden = false;
  clearTimeout(toastTimer); toastTimer = setTimeout(() => { box.hidden = true; }, 5000);
}

export function confirmDialog(title, text, action) {
  const dialog = $("confirm");
  $("confirmTitle").textContent = title; $("confirmText").textContent = text; $("confirmYes").textContent = action;
  dialog.returnValue = "no"; dialog.showModal();
  return new Promise(resolve => dialog.addEventListener("close", () => resolve(dialog.returnValue === "yes"), { once: true }));
}

/** Vẽ mã QR từ các hàng "0"/"1" do server tạo. */
export function qrImage(rows, label) {
  const size = rows.length + 8, ns = "http://www.w3.org/2000/svg", svg = document.createElementNS(ns, "svg"), path = document.createElementNS(ns, "path");
  svg.setAttribute("viewBox", `0 0 ${size} ${size}`); svg.setAttribute("role", "img"); svg.setAttribute("aria-label", label); svg.setAttribute("class", "qr"); svg.setAttribute("shape-rendering", "crispEdges");
  path.setAttribute("d", rows.flatMap((row, y) => [...row].map((c, x) => c === "1" ? `M${x + 4} ${y + 4}h1v1h-1z` : "")).join("")); svg.append(path);
  return svg;
}

/**
 * Hộp nhập liệu dùng chung. fields: [{name, label, type, ...thuộc tính input, options}]; submit nhận dữ liệu và có thể ném lỗi để hiện ngay trong hộp.
 * Trả về kết quả của submit, hoặc null nếu người dùng hủy.
 */
export function formDialog({ title, text, fields, action, submit }) {
  const error = el("p", { className: "field-error", role: "alert" }), ok = el("button", { className: "primary" }, action);
  let result = null;
  const form = el("form", { className: "form-dialog" }, el("h2", {}, title), text && el("p", { className: "soft" }, text),
    fields.map(({ label, options, ...f }) => el("label", {}, label, options
      ? el("select", { name: f.name }, options.map(([value, name]) => el("option", { value, selected: value === f.value }, name)))
      : el("input", { required: true, autocomplete: "off", ...f }))),
    error, el("div", { className: "row" }, el("button", { type: "button", onclick: () => dialog.close() }, "Hủy"), ok));
  const dialog = el("dialog", {}, form);
  form.addEventListener("submit", async e => {
    e.preventDefault(); ok.disabled = true; error.textContent = "";
    const data = Object.fromEntries(fields.map(f => [f.name, f.type === "number" ? Number(form.elements[f.name].value) : form.elements[f.name].value.trim()]));
    try { result = await submit(data) ?? true; dialog.close(); } catch (e2) { error.textContent = e2.message; } finally { ok.disabled = false; }
  });
  document.body.append(dialog); dialog.showModal();
  return new Promise(resolve => dialog.addEventListener("close", () => { dialog.remove(); resolve(result); }, { once: true }));
}

/** Chỉ dựng lại khi dữ liệu đổi, để không mất vị trí cuộn, ô đang chọn hay nút đang bấm. */
export function onChange(render) {
  let previous;
  return data => { const next = JSON.stringify(data); if (next !== previous) { previous = next; render(data); } };
}
