import { login, logout, onLoginNeeded, user } from "./api.js";
import { $, el } from "./ui.js";

let waiting = null;

/** Mở hộp đăng nhập; nhiều thao tác cùng cần thì dùng chung một hộp. */
function ask() {
  if (waiting) return waiting;
  const dialog = $("loginDialog");
  $("loginError").textContent = ""; $("loginForm").reset(); dialog.showModal();
  dialog.returnValue = "";
  waiting = new Promise(resolve => dialog.addEventListener("close", () => { waiting = null; showAccount(); resolve(dialog.returnValue === "ok"); }, { once: true }));
  return waiting;
}

export const openLogin = ask;

/** Khung mời đăng nhập cho các trang cần tài khoản. */
export const loginPrompt = text => el("div", { className: "card prompt" }, el("p", {}, text), el("button", { type: "button", className: "primary", onclick: ask }, "Đăng nhập"));

export function showAccount() {
  $("account").replaceChildren(...(user
    ? [el("span", {}, user.fullName || user.username), el("button", { type: "button", onclick: async () => { try { await logout(); } catch { /* phiên phía server sẽ tự hết hạn */ } showAccount(); } }, "Đăng xuất")]
    : [el("button", { type: "button", onclick: ask }, "Đăng nhập")]));
}

export function startLogin() {
  onLoginNeeded(ask);
  $("loginCancel").addEventListener("click", () => $("loginDialog").close());
  $("loginForm").addEventListener("submit", async e => {
    e.preventDefault();
    const { username, password } = e.target.elements;
    $("loginSubmit").disabled = true; $("loginError").textContent = "";
    try { await login(username.value, password.value); $("loginDialog").close("ok"); }
    catch (error) { $("loginError").textContent = error.message; password.select(); }
    finally { $("loginSubmit").disabled = false; }
  });
  showAccount();
}
