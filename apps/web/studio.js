import {
  app,
  esc,
  api,
  notice,
  bindForm,
  link,
  dialog,
  close,
  empty,
  heading,
  petPath,
  speciesName,
  field,
  perform,
} from "./ui.js";
import { petPage, createPet } from "./pets.js";
import { jobsPage } from "./jobs.js";
import { worldPage } from "./world.js";

const brand =
  '<span class="brand"><span class="brand-icon" aria-hidden="true">❧</span><b>栖野</b><i></i><small>动物数字孪生工作室</small></span>';
let user = null,
  serial = 0,
  timer;
const authForm = (register) =>
  '<form id="auth-form">' +
  (register
    ? field(
        "称呼",
        '<input name="display_name" maxlength="60" required autocomplete="nickname">',
      )
    : "") +
  field(
    "邮箱",
    '<input type="email" name="email" required autocomplete="email" placeholder="you@example.com">',
  ) +
  field(
    "密码",
    '<input type="password" name="password" required ' +
      (register
        ? 'minlength="10" autocomplete="new-password" placeholder="至少 10 个字符"'
        : 'autocomplete="current-password"') +
      ">",
  ) +
  '<button type="submit" class="primary wide">' +
  (register ? "创建账户" : "进入工作室") +
  ' <span>→</span></button><p class="switch">' +
  (register
    ? "已有账户？ " + link("/login", "登录")
    : "第一次来？ " + link("/register", "注册账户")) +
  "</p></form>";
function authPage(register, path) {
  app.innerHTML =
    '<header class="mast">' +
    brand +
    '</header><main id="main" class="welcome"><section class="auth-card"><h1>' +
    (register ? "创建账户" : "欢迎回来") +
    "</h1><p>从一张真实照片，建立属于你家宠物的数字档案。</p>" +
    authForm(register) +
    '</section><figure class="cover"><img class="land" src="/meadow.webp" alt="像素画风的草地、池塘与远山"><div class="cover-cap"><span>田野观察样本</span><strong>Chelsea</strong><small>虎斑猫 · 依据真实照片生成</small></div><img class="cover-pet" src="/examples/chelsea/master.png" alt="Chelsea 的像素母图"><button class="photo-inset" id="see-source"><img src="/examples/chelsea/photo.png" alt="查看 Chelsea 的真实照片"><span>原始照片 ↗</span></button></figure></main>';
  bindForm(app, "#auth-form", async (f) => {
    const result = await api("/auth/" + (register ? "register" : "login"), {
      method: "POST",
      body: Object.fromEntries(f),
    });
    user = result.user;
    if (path.startsWith("/pet/")) await render();
    else location.hash = "/pets";
  });
  app.querySelector("#see-source").onclick = () =>
    dialog(
      '<h2>Chelsea 的原始照片</h2><img class="full" src="/examples/chelsea/photo.png" alt="Chelsea 的面部特写"><p>Stefan van der Walt 摄，CC0。身体、尾巴和背面花纹为示例补全，待多角度照片确认。</p>',
    );
}
function workspace(path) {
  const section = path.split("/")[1];
  const links = [
    ["pets", "我的宠物"],
    ["jobs", "生成记录"],
    ["world", "虚拟世界"],
    ["account", "个人账户"],
  ];
  app.innerHTML =
    '<header class="bar"><a href="#/pets">' +
    brand +
    '</a><nav aria-label="主导航">' +
    links
      .map(([p, l]) =>
        link(
          "/" + p,
          l,
          p === section || (section === "pet" && p === "pets") ? "active" : "",
        ),
      )
      .join("") +
    '</nav><button id="logout" class="quiet">退出</button></header><main id="main" class="workspace"></main>';
  app.querySelector("#logout").onclick = (e) =>
    perform(e.currentTarget, async () => {
      await api("/auth/logout", { method: "POST" });
      user = null;
      location.hash = "/login";
    });
  return app.querySelector("main");
}
async function library(root) {
  const pets = await api("/pets");
  root.innerHTML =
    heading(
      "我的宠物",
      "管理真实照片、身份档案与已确认的数字形象。",
      '<button id="new-pet" class="primary">＋ 新建宠物</button>',
    ) +
    (pets.length
      ? '<div class="grid">' +
        pets
          .map(
            (p) =>
              '<a class="pet-card" href="#' +
              petPath(p) +
              '"><div class="pet-thumb" data-thumb="' +
              esc(p.id) +
              '"><span>' +
              speciesName(p.species) +
              '</span></div><div class="card-info"><small>' +
              speciesName(p.species) +
              "</small><h2>" +
              esc(p.name) +
              '</h2><span class="arrow">↗</span></div></a>',
          )
          .join("") +
        "</div>"
      : empty("还没有宠物档案", "创建档案后即可上传照片，开始识别与建模。"));
  root.querySelector("#new-pet").onclick = () => createPet();
  await Promise.allSettled(
    pets.map(async (p) => {
      const photos = await api("/pets/" + p.id + "/photos");
      if (photos.length) {
        const box = root.querySelector(
          '[data-thumb="' + CSS.escape(p.id) + '"]',
        );
        if (box) {
          const img = new Image();
          img.alt = p.name;
          img.loading = "lazy";
          img.src = photos[0].url;
          box.replaceChildren(img);
        }
      }
    }),
  );
}
function account(root) {
  root.innerHTML =
    heading("个人账户") +
    '<div class="two"><section class="panel"><h2>个人资料</h2><form id="profile">' +
    field("登录邮箱", '<input disabled value="' + esc(user.email) + '">') +
    field(
      "称呼",
      '<input name="display_name" maxlength="60" required value="' +
        esc(user.display_name) +
        '">',
    ) +
    '<button type="submit">保存资料</button></form></section><section class="panel"><h2>修改密码</h2><form id="password">' +
    field(
      "当前密码",
      '<input required name="current_password" type="password" autocomplete="current-password">',
    ) +
    field(
      "新密码",
      '<input required name="new_password" type="password" minlength="10" autocomplete="new-password">',
    ) +
    '<button type="submit">更新密码</button></form></section></div>';
  bindForm(root, "#profile", async (f) => {
    user = await api("/me", { method: "PATCH", body: Object.fromEntries(f) });
    notice("个人资料已保存");
  });
  bindForm(root, "#password", async (f, form) => {
    const updated = await api("/me/password", { method: "POST", body: Object.fromEntries(f) });
    user = updated.user;
    form.reset();
    notice("密码已更新，其他会话已退出");
  });
}
export async function render() {
  const run = ++serial;
  clearTimeout(timer);
  close();
  const path = location.hash.slice(1) || "/pets";
  if (!user) {
    try {
      user = await api("/me");
    } catch (e) {
      if (e.status !== 401) {
        app.innerHTML =
          '<main class="workspace"><h1>无法连接工作室</h1><p>' +
          esc(e.message) +
          '</p><button id="retry">重试</button></main>';
        app.querySelector("#retry").onclick = render;
        return;
      }
    }
  }
  if (run !== serial) return;
  if (!user) {
    authPage(path === "/register", path);
    return;
  }
  if (path === "/login" || path === "/register") {
    location.hash = "/pets";
    return;
  }
  const root = workspace(path);
  root.setAttribute("aria-busy", "true");
  try {
    if (path === "/jobs") {
      await jobsPage(root, render);
      if (run === serial)
        timer = setTimeout(function refreshJobs() {
          if (run !== serial) return;
          if (
            !document.querySelector("dialog").open &&
            document.visibilityState === "visible"
          )
            jobsPage(root, render).catch((e) => notice(e.message, true));
          timer = setTimeout(refreshJobs, 5000);
        }, 5000);
    } else if (path === "/world") await worldPage(root);
    else if (path === "/account") account(root);
    else if (path.startsWith("/pet/")) {
      const [, , id, tab] = path.split("/");
      await petPage(
        root,
        encodeURIComponent(decodeURIComponent(id)),
        tab || "model",
        render,
      );
    } else await library(root);
  } catch (e) {
    if (run !== serial) return;
    if (e.status === 401) {
      user = null;
      location.hash = "/login";
      return;
    }
    root.innerHTML =
      heading("页面暂时无法打开", e.message) +
      link("/pets", "返回宠物列表", "button");
  } finally {
    root.removeAttribute("aria-busy");
  }
}
window.addEventListener("hashchange", render);
render();
