import {
  esc,
  api,
  notice,
  dialog,
  close,
  bindForm,
  field,
  empty,
  stages,
  media,
  fileOf,
  perform,
  confirmAction,
} from "./ui.js";
import { actionOptions, directionOptions, importForm } from "./pets.js";
import { preview } from "./playback.js";

export function assetDetails(a) {
  const pic = media(a);
  return (
    "<h2>" +
    esc(stages[a.kind] || a.kind) +
    " · v" +
    esc(a.version) +
    "</h2>" +
    (pic
      ? '<div class="asset-stage"><img src="' +
        esc(pic.url) +
        '" alt="生成结果预览"></div>'
      : "") +
    "<details open><summary>质量检测</summary><pre>" +
    esc(JSON.stringify(a.quality, null, 2)) +
    "</pre></details><details><summary>来源与生成参数</summary><pre>" +
    esc(JSON.stringify(a.provenance, null, 2)) +
    '</pre></details><details><summary>下载单个文件</summary><ul class="files">' +
    a.files
      .map(
        (f) =>
          '<li><a download href="' +
          esc(f.url) +
          '">' +
          esc(f.name) +
          "</a></li>",
      )
      .join("") +
    '</ul></details><a class="button" download href="/api/assets/' +
    esc(a.id) +
    '/export">导出 ZIP 资产包</a>'
  );
}
export function assetLibrary(root, assets, refresh) {
  root.innerHTML = assets.length
    ? '<div class="grid">' +
      assets
        .map((a) => {
          const p = media(a);
          return (
            '<article class="asset-card"><div class="asset-stage">' +
            (p
              ? '<img loading="lazy" src="' +
                esc(p.url) +
                '" alt="' +
                esc(a.action || a.kind) +
                '">'
              : "") +
            '</div><div class="card-info"><small>v' +
            esc(a.version) +
            " · " +
            esc(a.active ? "当前版本" : a.status) +
            "</small><h3>" +
            esc(stages[a.kind] || a.kind) +
            " " +
            esc(a.action) +
            '</h3><div class="row"><button class="small" data-open="' +
            esc(a.id) +
            '">查看与导出</button>' +
            (!a.active && a.status === "approved"
              ? '<button class="quiet small" data-activate="' +
                esc(a.id) +
                '">切换版本</button>'
              : "") +
            "</div></div></article>"
          );
        })
        .join("") +
      "</div>"
    : empty(
        "尚无生成资产",
        "处理完成后的母图、多角度参考与动画版本会出现在这里。",
      );
  for (const b of root.querySelectorAll("[data-open]"))
    b.onclick = () =>
      dialog(assetDetails(assets.find((a) => a.id === b.dataset.open)));
  for (const b of root.querySelectorAll("[data-activate]"))
    b.onclick = () =>
      confirmAction(
        "启用这个资产版本？",
        "同一动作的当前版本会被替换。切换母图或参考图后需要重新选择匹配的下游资产。",
        async () => {
          await api("/assets/" + b.dataset.activate + "/activate", {
            method: "POST",
          });
          await refresh();
        },
      );
}
export async function animationLab(root, pet, assets, catalog) {
  const clips = assets.filter((a) => a.kind === "animation" && a.active);
  root.innerHTML =
    '<div class="two"><section class="panel"><h2>生成动作</h2><form id="motion">' +
    field(
      "自然动作",
      '<select name="action">' + actionOptions(catalog) + "</select>",
    ) +
    field(
      "观察方向",
      '<select name="direction">' + directionOptions + "</select>",
    ) +
    '<p id="keyposes"></p><div class="row"><button type="submit" class="primary">生成动作版本</button><button type="button" id="import-motion" class="quiet">导入精灵图 / GIF</button></div></form></section><section class="panel"><h2>当前动作库</h2>' +
    (clips.length
      ? '<div class="clip-list">' +
        clips
          .map(
            (a) =>
              '<button data-play="' +
              esc(a.id) +
              '"><b>▷ ' +
              esc(
                catalog.actions.find((x) => x.id === a.action)?.label ||
                  a.action,
              ) +
              "</b><small>" +
              esc(a.direction) +
              " · v" +
              esc(a.version) +
              "</small></button>",
          )
          .join("") +
        '</div><button class="quiet" id="compose">连续动作编排</button>'
      : empty(
          "还没有获准播放的动作",
          "确认母图和四面参考后，生成第一个待机动作并审核。",
        )) +
    "</section></div>";
  const select = root.querySelector("[name=action]");
  const describe = () => {
    let a = catalog.actions.find((x) => x.id === select.value);
    root.querySelector("#keyposes").textContent = a
      ? (a.description?.zh || "") + " · " + a.frameCount + " 帧"
      : "";
  };
  describe();
  select.onchange = describe;
  bindForm(root, "#motion", async (f) => {
    await api("/jobs", {
      method: "POST",
      body: {
        pet_id: pet.id,
        kind: "animation",
        ...Object.fromEntries(f),
        force: true,
      },
    });
    location.hash = "/jobs";
  });
  root.querySelector("#import-motion").onclick = () =>
    importForm(pet, catalog, true);
  for (const b of root.querySelectorAll("[data-play]"))
    b.onclick = () =>
      perform(b, () =>
        preview([clips.find((a) => a.id === b.dataset.play)], clips),
      );
  if (clips.length) {
    const fix = document.createElement("button");
    fix.className = "quiet";
    fix.textContent = "修复指定帧";
    root.querySelector("#compose").after(fix);
    fix.onclick = () => {
      const d = dialog(
        '<h2>修复指定帧</h2><form id="repair">' +
          field(
            "当前动作",
            '<select name="asset">' +
              clips
                .map(
                  (c) =>
                    '<option value="' +
                    esc(c.id) +
                    '">' +
                    esc(c.action) +
                    " / " +
                    esc(c.direction) +
                    "</option>",
                )
                .join("") +
              "</select>",
          ) +
          field(
            "帧序号（从 1 开始）",
            '<input name="frame" type="number" min="1" max="64" required>',
          ) +
          field(
            "需要纠正的外观或姿势",
            '<textarea name="issue" maxlength="500" required></textarea>',
          ) +
          '<button type="submit" class="primary">提交修复版本</button></form>',
      );
      bindForm(d, "#repair", async (f) => {
        const clip = clips.find((c) => c.id === f.get("asset"));
        await api("/jobs", {
          method: "POST",
          body: {
            pet_id: pet.id,
            kind: "animation",
            action: clip.action,
            direction: clip.direction,
            force: true,
            repair_index: Number(f.get("frame")) - 1,
            issue: f.get("issue"),
          },
        });
        close();
        location.hash = "/jobs";
      });
    };
  }
  root.querySelector("#compose")?.addEventListener("click", () => {
    const d = dialog(
      '<h2>连续动作编排</h2><p>按播放顺序添加动作。预览会从已确认的资产中查找衔接姿势。</p><select id="pick">' +
        clips
          .map(
            (c) =>
              '<option value="' +
              esc(c.id) +
              '">' +
              esc(c.action) +
              " / " +
              esc(c.direction) +
              "</option>",
          )
          .join("") +
        '</select><div class="row"><button id="add">添加</button><button class="quiet" id="undo">撤回</button></div><ol id="sequence"></ol><button class="primary" id="play-sequence" disabled>播放序列</button>',
    );
    const plan = [];
    const draw = () => {
      d.querySelector("#sequence").innerHTML = plan
        .map((c) => "<li>" + esc(c.action) + " · " + esc(c.direction) + "</li>")
        .join("");
      d.querySelector("#play-sequence").disabled = !plan.length;
    };
    d.querySelector("#add").onclick = () => {
      plan.push(clips.find((c) => c.id === d.querySelector("#pick").value));
      draw();
    };
    d.querySelector("#undo").onclick = () => {
      plan.pop();
      draw();
    };
    d.querySelector("#play-sequence").onclick = (e) =>
      perform(e.currentTarget, () => preview(plan, clips));
  });
}
