export const app = document.querySelector("#app");
export const esc = (value) =>
  String(value ?? "").replace(
    /[&<>"']/g,
    (c) =>
      ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[
        c
      ],
  );
export const fmt = (date) =>
  date
    ? new Date(typeof date === "number" ? date * 1000 : date).toLocaleString(
        "zh-CN",
        { hour12: false },
      )
    : "—";
export const speciesName = (value) =>
  ({ cat: "猫", dog: "狗" })[value] || "宠物";
export const stages = {
  analysis: "照片分析",
  master: "标准母图",
  views: "多角度参考",
  animation: "动作动画",
};
export const statusName = {
  Pending: "排队中",
  Analyzing: "识别中",
  Generating: "生成中",
  Processing: "处理中",
  Validating: "质量检查",
  AwaitingReview: "等待确认",
  Completed: "已完成",
  Failed: "失败",
  Cancelled: "已取消",
  Rejected: "已驳回",
};
export function badge(s) {
  return '<span class="badge">' + esc(statusName[s] || s) + "</span>";
}
export const link = (path, label, cls = "") =>
  '<a class="' + cls + '" href="#' + esc(path) + '">' + esc(label) + "</a>";
export function el(tag, attrs = {}, ...children) {
  const node = document.createElement(tag);
  for (const [key, val] of Object.entries(attrs)) {
    if (key.startsWith("on")) node.addEventListener(key.slice(2), val);
    else node.setAttribute(key, String(val));
  }
  node.append(...children);
  return node;
}
export async function api(path, options = {}) {
  const {
    method = "GET",
    body,
    signal,
    headers = {},
    withMeta = false,
  } = options;
  const form = body instanceof FormData;
  const r = await fetch("/api" + path, {
    method,
    signal,
    credentials: "same-origin",
    cache: "no-store",
    headers: {
      ...(body && !form ? { "Content-Type": "application/json" } : {}),
      ...headers,
    },
    body: body === undefined ? undefined : form ? body : JSON.stringify(body),
  });
  let data = null;
  if (r.status !== 204) {
    const t = await r.text();
    if (t) {
      try {
        data = JSON.parse(t);
      } catch {
        data = { detail: t.slice(0, 180) };
      }
    }
  }
  if (!r.ok) {
    const detail = data?.detail || data?.error || r.statusText;
    const error = new Error(
      Array.isArray(detail)
        ? detail.map((x) => x.msg || x).join(" · ")
        : typeof detail === "string"
          ? detail
          : JSON.stringify(detail),
    );
    error.status = r.status;
    throw error;
  }
  return withMeta ? { data, etag: r.headers.get("etag") } : data;
}
export function notice(message, bad = false) {
  if (bad && d.open) {
    let feedback = d.querySelector("[role=alert]");
    if (!feedback) {
      feedback = el("p", { role: "alert", class: "error-msg" });
      d.querySelector("#dialog-content").append(feedback);
    }
    feedback.textContent = message;
    feedback.scrollIntoView({ block: "nearest" });
    return;
  }
  const box = document.querySelector("#notice");
  box.classList.toggle("bad", bad);
  box.textContent = message;
  box.classList.add("show");
  clearTimeout(notice.timer);
  notice.timer = setTimeout(() => box.classList.remove("show"), 5000);
}
const d = document.querySelector("#dialog");
export function close() {
  d.close();
}
export function dialog(html) {
  document.querySelector("#dialog-content").innerHTML = html;
  if (!d.open) d.showModal();
  return d;
}
d.querySelector(".close").addEventListener("click", close);
export function confirmAction(title, description, callback) {
  const panel = dialog(
    "<h2>" +
      esc(title) +
      "</h2><p>" +
      esc(description) +
      '</p><div class="row"><button class="danger" id="confirm-go">确认</button><button class="quiet" id="confirm-back">返回</button></div>',
  );
  panel.querySelector("#confirm-go").onclick = (e) =>
    perform(e.currentTarget, async () => {
      await callback();
      close();
    });
  panel.querySelector("#confirm-back").onclick = close;
}
export async function perform(button, fn) {
  if (button?.disabled) return;
  if (button) {
    button.disabled = true;
    button.setAttribute("aria-busy", "true");
  }
  try {
    await fn();
  } catch (e) {
    notice(e.message, true);
  } finally {
    if (button) {
      button.disabled = false;
      button.removeAttribute("aria-busy");
    }
  }
}
export function bindForm(scope, id, fn) {
  scope.querySelector(id)?.addEventListener("submit", (e) => {
    e.preventDefault();
    const form = e.currentTarget;
    perform(form.querySelector("[type=submit]"), () =>
      fn(new FormData(form), form),
    );
  });
}
export function field(label, control) {
  return "<label><span>" + esc(label) + "</span>" + control + "</label>";
}
export function empty(title, body, action = "") {
  return (
    '<div class="empty"><span class="sprout" aria-hidden="true">❧</span><h3>' +
    esc(title) +
    "</h3><p>" +
    esc(body) +
    "</p>" +
    action +
    "</div>"
  );
}
export function heading(title, desc = "", action = "") {
  return (
    '<header class="page-head"><div><h1>' +
    esc(title) +
    "</h1>" +
    (desc ? "<p>" + esc(desc) + "</p>" : "") +
    "</div>" +
    action +
    "</header>"
  );
}
export function fileOf(asset, pattern) {
  return (asset?.files || []).find((f) => pattern.test(f.name));
}
export function media(asset) {
  return (
    fileOf(asset, /preview\.gif$/i) ||
    fileOf(asset, /^(master|views|image|reference).*\.png$/i) ||
    fileOf(asset, /\.png$/i)
  );
}
export function petPath(pet, tab = "") {
  return "/pet/" + encodeURIComponent(pet.id) + (tab ? "/" + tab : "");
}
