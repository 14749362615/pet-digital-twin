import {
  esc,
  heading,
  api,
  field,
  bindForm,
  notice,
  empty,
  link,
} from "./ui.js";
import { directionOptions } from "./pets.js";
export async function worldPage(root) {
  const [response, pets, build] = await Promise.all([
    api("/world", { withMeta: true }),
    api("/pets"),
    fetch("/downloads/PetHabitat-Windows.zip", { method: "HEAD" }).catch(
      () => null,
    ),
  ]);
  const world = response.data;
  let etag = response.etag;
  const placed = new Map(world.pets.map((p) => [p.pet_id, p]));
  root.innerHTML =
    heading("虚拟世界", "选择场景和宠物，在 Unity 客户端观察它们的自然活动。") +
    '<div class="world-banner"><img src="/home.webp" alt="住宅里的窗边软垫、食水碗和客厅"><div><small>UNITY · WINDOWS</small><h2>栖野观察窗</h2>' +
    (build?.ok
      ? '<a class="button" href="/downloads/PetHabitat-Windows.zip" download>下载 Windows 客户端 ↓</a>'
      : "<span>使用工程自带的 Unity 客户端</span>") +
    '</div></div><section class="panel"><h2>世界设置</h2><p>在客户端输入服务地址 <code>' +
    esc(location.origin) +
    '</code>，登录同一个账户。宠物需要至少一个已审核的动画。</p><form id="world-form">' +
    field(
      "场景",
      '<select id="scene"><option value="home">温馨住宅</option><option value="meadow">林间草地</option><option value="orchard">果园</option></select>',
    ) +
    (pets.length
      ? "<table><thead><tr><th>加入世界</th><th>X 坐标</th><th>Y 坐标</th><th>朝向</th></tr></thead><tbody>" +
        pets
          .map((p) => {
            const w = placed.get(p.id);
            return (
              '<tr data-membership="' +
              esc(p.id) +
              '"><td><label class="check"><input type="checkbox" ' +
              (w ? "checked" : "") +
              ">" +
              esc(p.name) +
              "</label></td>" +
              ["x", "y"]
                .map(
                  (k) =>
                    '<td><input type="number" aria-label="' +
                    k +
                    '" data-coordinate="' +
                    k +
                    '" step="any" min="-1000" max="1000" value="' +
                    esc(w?.[k] ?? 0) +
                    '"></td>',
                )
                .join("") +
              '<td><select aria-label="朝向">' +
              directionOptions +
              "</select></td></tr>"
            );
          })
          .join("") +
        "</tbody></table>"
      : empty(
          "尚无宠物可选",
          "建立宠物档案并完成动画审核后，即可加入世界。",
          link("/pets", "管理宠物", "sub-link"),
        )) +
    '<button type="submit" class="primary">保存世界设置</button></form></section>';
  root.querySelector("#scene").value = world.scene;
  for (const row of root.querySelectorAll("[data-membership]"))
    row.querySelector("select").value =
      placed.get(row.dataset.membership)?.direction || "right";
  bindForm(root, "#world-form", async () => {
    const members = [...root.querySelectorAll("[data-membership]")]
      .filter((row) => row.querySelector("[type=checkbox]").checked)
      .map((row) => ({
        pet_id: row.dataset.membership,
        x: Number(row.querySelector("[data-coordinate=x]").value),
        y: Number(row.querySelector("[data-coordinate=y]").value),
        direction: row.querySelector("select").value,
      }));
    try {
      const saved = await api("/world", {
        method: "PUT",
        headers: etag ? { "If-Match": etag } : {},
        withMeta: true,
        body: { scene: root.querySelector("#scene").value, pets: members },
      });
      etag = saved.etag;
      notice("世界设置已保存");
    } catch (e) {
      if (e.status !== 412) throw e;
      const b = document.createElement("button");
      b.type = "button";
      b.className = "quiet";
      b.textContent = "重新载入最新世界设置";
      b.onclick = () =>
        worldPage(root).catch((err) => notice(err.message, true));
      if (!root.querySelector("[data-reload]")) {
        b.dataset.reload = "world";
        root.querySelector("#world-form").append(b);
      }
      throw new Error("世界已在其他客户端更新。请重新载入，再确认所需的更改。");
    }
  });
}
