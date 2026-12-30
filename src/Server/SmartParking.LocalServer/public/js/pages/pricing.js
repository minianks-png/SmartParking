import { api } from "../api.js";
import { $, el, money, kindName, toast, onChange } from "../ui.js";

let editing = false;
const note = p => `Gửi dưới ${p.min_overnight_hours} giờ thì tính giá trong ngày, dù có qua 0 giờ.`;

const draw = onChange(prices => {
  $("guidePrices").replaceChildren(...prices.map(p => el("tr", {}, el("td", {}, kindName(p.vehicle_type)), el("td", {}, money(p.day_fee)), el("td", {}, money(p.overnight_fee)))));
  $("guidePriceNote").textContent = prices.map(p => prices.length > 1 && prices[0].min_overnight_hours !== prices[1].min_overnight_hours ? `${kindName(p.vehicle_type)}: ${note(p)}` : note(p)).filter((t, i, all) => all.indexOf(t) === i).join(" ");
  if (!editing) view(prices);
});

function view(prices) {
  editing = false;
  $("priceEditor").replaceChildren(
    el("dl", { className: "prices" }, prices.flatMap(p => [el("dt", {}, kindName(p.vehicle_type)), el("dd", {}, `${money(p.day_fee)} trong ngày`), el("dd", {}, `${money(p.overnight_fee)} mỗi đêm`), el("dd", { className: "soft" }, note(p))])),
    el("button", { type: "button", onclick: () => edit(prices) }, "Đổi bảng giá"));
}

function edit(prices) {
  editing = true;
  const field = (p, name, text, max, step) => el("label", {}, text, el("input", { type: "number", name: p.vehicle_type + "." + name, value: p[name], min: 0, max, step, required: true }));
  const save = el("button", { className: "primary" }, "Lưu bảng giá");
  const form = el("form", { className: "price-form", onsubmit: async e => {
    e.preventDefault(); save.disabled = true;
    try {
      const next = [];
      for (const p of prices) {
        const body = { vehicle_type: p.vehicle_type };
        for (const name of ["day_fee", "overnight_fee", "min_overnight_hours"]) body[name] = Number(form.elements[p.vehicle_type + "." + name].value);
        next.push(await api("pricing", body));
      }
      toast("Đã lưu bảng giá. Xe ra từ bây giờ tính theo giá mới."); editing = false; draw(next); view(next);
    } catch (error) { toast(error.message, "err"); save.disabled = false; }
  } }, prices.map(p => el("fieldset", {}, el("legend", {}, kindName(p.vehicle_type)), field(p, "day_fee", "Trong ngày (₫)", 10000000, 500), field(p, "overnight_fee", "Mỗi đêm (₫)", 10000000, 500), field(p, "min_overnight_hours", "Tính đêm khi gửi từ (giờ)", 24, 1))),
    el("div", { className: "row" }, el("button", { type: "button", onclick: () => view(prices) }, "Hủy"), save));
  $("priceEditor").replaceChildren(form);
}

export async function refreshPrices() { draw(await api("pricing")); }
