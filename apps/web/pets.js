import {
  esc,
  field,
  dialog,
  bindForm,
  api,
  notice,
  close,
  heading,
  link,
  petPath,
  speciesName,
  empty,
  confirmAction,
  media,
  stages,
  perform,
} from "./ui.js";
import { animationLab, assetLibrary } from "./library.js";

export function createPet() {
  const panel = dialog(
    '<h2>新建宠物档案</h2><form id="new-form">' +
      field(
        "宠物名字",
        '<input name="name" required maxlength="60" autofocus>',
      ) +
      field(
        "动物种类",
        '<select name="species"><option value="cat">猫</option><option value="dog">狗</option></select>',
      ) +
      '<button type="submit" class="primary">建立档案</button></form>',
  );
  bindForm(panel, "#new-form", async (f) => {
    const pet = await api("/pets", {
      method: "POST",
      body: Object.fromEntries(f),
    });
    close();
    location.hash = petPath(pet);
  });
}
function editPet(pet, refresh) {
  const panel = dialog(
    '<h2>档案设置</h2><form id="edit-pet">' +
      field(
        "宠物名字",
        '<input name="name" required value="' +
          esc(pet.name) +
          '" maxlength="60">',
      ) +
      '<button type="submit">保存</button></form><hr><button class="danger" id="delete-pet">删除宠物及关联数据</button>',
  );
  bindForm(panel, "#edit-pet", async (f) => {
    await api("/pets/" + pet.id, {
      method: "PATCH",
      body: Object.fromEntries(f),
    });
    await refresh();
  });
  panel.querySelector("#delete-pet").onclick = () =>
    confirmAction(
      "删除「" + pet.name + "」？",
      "原始照片、身份档案和所有版本的动画资产都会删除。",
      async () => {
        await api("/pets/" + pet.id, { method: "DELETE" });
        location.hash = "/pets";
      },
    );
}
export async function petPage(root, id, tab, refresh) {
  const path = "/pets/" + id;
  const [pet, photos, profile, assets] = await Promise.all([
    api(path),
    api(path + "/photos"),
    api(path + "/profile"),
    api(path + "/assets"),
  ]);
  const catalog = await api("/catalog?species=" + pet.species);
  const tabs = [
    ["model", "建模工作室"],
    ["animation", "动作实验室"],
    ["assets", "资产版本"],
  ];
  root.innerHTML =
    link("/pets", "← 我的宠物", "back") +
    heading(
      pet.name,
      speciesName(pet.species) + " · " + pet.id,
      '<button class="quiet" id="edit">档案设置</button>',
    ) +
    '<nav class="tabs">' +
    tabs
      .map(([t, l]) => link(petPath(pet, t), l, t === tab ? "active" : ""))
      .join("") +
    '</nav><div id="section"></div>';
  root.querySelector("#edit").onclick = () => editPet(pet, refresh);
  const section = root.querySelector("#section");
  if (tab === "assets") {
    assetLibrary(section, assets, refresh);
    return;
  }
  if (tab === "animation") {
    await animationLab(section, pet, assets, catalog, refresh);
    return;
  }
  const active = (k) => assets.find((a) => a.kind === k && a.active);
  const context = {
    analysis: photos.length > 0,
    master: profile.current,
    views: !!active("master"),
  };
  section.innerHTML =
    '<div class="two model"><section class="panel"><div class="section-head"><h2>真实照片</h2><span>' +
    photos.length +
    ' 张</span></div><form id="upload">' +
    field(
      "补充同一只宠物的正面、侧面或全身照片",
      '<input type="file" name="files" accept="image/png,image/jpeg,image/webp" multiple required>',
    ) +
    '<button type="submit" class="small">上传照片</button></form><div class="photos">' +
    photos
      .map(
        (p) =>
          '<figure><img src="' +
          esc(p.url) +
          '" alt="宠物原始照片"><figcaption><button data-quality="' +
          esc(p.id) +
          '">质量详情</button><button data-remove="' +
          esc(p.id) +
          '" class="text-btn">移除</button></figcaption></figure>',
      )
      .join("") +
    '</div></section><section class="panel"><div class="section-head"><h2>身份档案</h2><span>v' +
    esc(profile.version ?? 0) +
    "</span></div>" +
    (Object.keys(profile.features || {}).length
      ? '<dl class="traits">' +
        Object.entries(profile.features)
          .map(
            ([k, v]) =>
              "<dt>" +
              esc(k) +
              "</dt><dd>" +
              esc(typeof v === "object" ? JSON.stringify(v) : v) +
              "</dd>",
          )
          .join("") +
        '</dl><button class="quiet small" id="correct">纠正识别结果</button>'
      : empty(
          "等待照片分析",
          "上传照片、运行分析并确认结果后，识别特征会出现在这里。",
        )) +
    '</section></div><section class="panel"><h2>建模流程</h2><div class="steps">' +
    ["analysis", "master", "views"]
      .map(
        (k, i) =>
          "<article><small>0" +
          (i + 1) +
          "</small><h3>" +
          stages[k] +
          "</h3>" +
          (active(k) && media(active(k))
            ? '<img class="stage-img" src="' +
              esc(media(active(k)).url) +
              '" alt="' +
              stages[k] +
              '">'
            : "<p>" +
              [
                "识别外貌特征，记录照片中无法确认的部分。",
                "生成像素形象，确认毛色、花纹与比例。",
                "对照已确认的母图，生成四面参考。",
              ][i] +
              "</p>") +
          '<button class="small" data-stage="' +
          k +
          '" ' +
          (context[k] ? "" : "disabled") +
          ">提交生成</button></article>",
      )
      .join("") +
    '</div><div class="row inset">' +
    link("/jobs", "查看生成与审核记录 →", "sub-link") +
    '<button id="import" class="quiet small">导入生成结果</button></div></section>';
  const traits = section.querySelector(".traits");
  if (traits && profile.unknown?.length) {
    traits.insertAdjacentHTML(
      "afterend",
      '<details class="uncertain"><summary>照片中无法确认的特征</summary><ul>' +
        profile.unknown.map((s) => "<li>" + esc(s) + "</li>").join("") +
        "</ul></details>",
    );
  }
  bindForm(section, "#upload", async (f) => {
    let count = 0;
    try {
      for (const file of f.getAll("files")) {
        const data = new FormData();
        data.append("file", file);
        await api(path + "/photos", { method: "POST", body: data });
        count++;
      }
    } finally {
      await refresh();
      if (count) notice("已保存 " + count + " 张照片");
    }
  });
  for (const b of section.querySelectorAll("[data-quality]"))
    b.onclick = () => {
      const p = photos.find((p) => p.id === b.dataset.quality);
      dialog(
        "<h2>照片质量</h2><pre>" +
          esc(JSON.stringify(p.quality, null, 2)) +
          "</pre>",
      );
    };
  for (const b of section.querySelectorAll("[data-remove]"))
    b.onclick = () =>
      confirmAction(
        "移除原始照片？",
        "照片变化后，需要重新分析并确认身份档案。",
        async () => {
          await api(path + "/photos/" + b.dataset.remove, { method: "DELETE" });
          await refresh();
        },
      );
  for (const b of section.querySelectorAll("[data-stage]"))
    b.onclick = () =>
      perform(b, async () => {
        await api("/jobs", {
          method: "POST",
          body: { pet_id: id, kind: b.dataset.stage },
        });
        location.hash = "/jobs";
      });
  section.querySelector("#import").onclick = () =>
    importForm(pet, catalog, false);
  section.querySelector("#correct")?.addEventListener("click", () => {
    const d = dialog(
      '<h2>纠正照片识别结果</h2><p>根据真实照片调整已识别的特征。无法确认的部分请保留为未知。</p><form id="features">' +
        field(
          "结构化特征",
          '<textarea name="features" rows="12">' +
            esc(JSON.stringify(profile.features, null, 2)) +
            "</textarea>",
        ) +
        '<button type="submit">保存新版本</button></form>',
    );
    bindForm(d, "#features", async (f) => {
      await api(path + "/profile", {
        method: "PATCH",
        body: { features: JSON.parse(f.get("features")) },
      });
      await refresh();
    });
  });
}
export const actionOptions = (catalog) =>
  catalog.actions
    .map(
      (a) =>
        '<option value="' +
        esc(a.id) +
        '">' +
        esc(a.label || a.id) +
        "</option>",
    )
    .join("");
export const directionOptions =
  '<option value="right">向右</option><option value="left">向左</option><option value="front">正面</option><option value="back">背面</option>';
export function importForm(pet, catalog, animation) {
  const options = animation
    ? '<option value="animation">动作原始文件</option>'
    : Object.entries(stages)
        .filter(([k]) => k !== "animation")
        .map(([k, v]) => '<option value="' + k + '">' + v + "</option>")
        .join("");
  const d = dialog(
    '<h2>导入生成结果</h2><p>上传基于这只宠物照片生成的文件，处理完成后进入审核。</p><form id="import-form">' +
      field("类型", '<select name="kind">' + options + "</select>") +
      (animation
        ? field(
            "动作",
            '<select name="action">' + actionOptions(catalog) + "</select>",
          ) +
          field(
            "方向",
            '<select name="direction">' + directionOptions + "</select>",
          ) +
          '<div class="triple">' +
          ["columns", "rows", "frame_count"]
            .map((k, i) =>
              field(
                ["列数", "行数", "帧数"][i],
                '<input name="' +
                  k +
                  '" type="number" min="1" max="64" placeholder="自动">',
              ),
            )
            .join("") +
          "</div>"
        : "") +
      field(
        animation ? "精灵图或 GIF" : "分析 JSON 或生成的 PNG",
        '<input name="file" type="file" required accept="' +
          (animation ? "image/png,image/gif" : "application/json,image/png") +
          '">',
      ) +
      '<button type="submit" class="primary">提交处理</button></form>',
  );
  bindForm(d, "#import-form", async (f) => {
    for (const [k, v] of [...f]) if (v === "") f.delete(k);
    await api("/pets/" + pet.id + "/imports", { method: "POST", body: f });
    close();
    location.hash = "/jobs";
  });
}
