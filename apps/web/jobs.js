import {
  esc,
  heading,
  empty,
  stages,
  badge,
  fmt,
  api,
  perform,
  dialog,
  close,
  notice,
  petPath,
  link,
} from "./ui.js";
import { assetDetails } from "./library.js";
export async function jobsPage(root, refresh) {
  const [jobs, pets] = await Promise.all([api("/jobs"), api("/pets")]);
  const names = new Map(pets.map((p) => [p.id, p]));
  root.innerHTML =
    heading(
      "生成记录",
      "查看实际执行阶段、检查输出，并决定哪些版本进入正式资产库。",
    ) +
    (jobs.length
      ? '<section class="panel table-wrap"><table><thead><tr><th>宠物与任务</th><th>来源</th><th>状态</th><th>更新时间</th><th></th></tr></thead><tbody>' +
        jobs
          .map(
            (j) =>
              "<tr><td><strong>" +
              esc(stages[j.kind] || j.kind) +
              " " +
              esc(j.action) +
              "</strong><small>" +
              esc(names.get(j.pet_id)?.name || j.pet_id) +
              "</small></td><td>" +
              esc(j.source === "import" ? "文件导入" : "服务端生成") +
              "</td><td>" +
              badge(j.status) +
              "</td><td>" +
              esc(fmt(j.updated_at)) +
              '</td><td><button class="small quiet" data-job="' +
              esc(j.id) +
              '">' +
              (j.status === "AwaitingReview" ? "审核结果" : "查看详情") +
              "</button></td></tr>",
          )
          .join("") +
        "</tbody></table></section>"
      : empty(
          "暂无生成记录",
          "在宠物档案的建模工作室中提交第一项分析。",
          link("/pets", "返回我的宠物", "button"),
        ));
  for (const button of root.querySelectorAll("[data-job]"))
    button.onclick = () =>
      perform(button, async () => {
        const j = await api("/jobs/" + button.dataset.job),
          pet = names.get(j.pet_id);
        const assets = j.result?.asset_id
          ? await api("/pets/" + j.pet_id + "/assets")
          : [];
        const a = assets.find((item) => item.id === j.result?.asset_id);
        const analysisReview =
          j.kind === "analysis" && j.result
            ? "<pre>" + esc(JSON.stringify(j.result, null, 2)) + "</pre>"
            : "";
        const photoList =
          j.status === "AwaitingReview"
            ? await api("/pets/" + j.pet_id + "/photos")
            : [];
        const ref = photoList.length
          ? '<h3>原始照片对照</h3><div class="review-photos">' +
            photoList
              .map(
                (p) =>
                  '<a target="_blank" rel="noopener" href="' +
                  esc(p.url) +
                  '"><img alt="宠物照片" src="' +
                  esc(p.url) +
                  '"></a>',
              )
              .join("") +
            "</div>"
          : "";
        let actions = [];
        if (j.status === "AwaitingReview")
          actions = [
            ["approve", "确认结果"],
            ["reject", "驳回"],
          ];
        if (["Failed", "Cancelled"].includes(j.status))
          actions = [["retry", "重试"]];
        if (
          [
            "Pending",
            "Processing",
            "Validating",
            "Generating",
            "Analyzing",
          ].includes(j.status)
        )
          actions = [["cancel", "取消任务"]];
        const d = dialog(
          "<h2>" +
            esc(stages[j.kind]) +
            " · " +
            esc(pet?.name) +
            "</h2>" +
            badge(j.status) +
            (j.error ? '<p class="error-msg">' + esc(j.error) + "</p>" : "") +
            ref +
            analysisReview +
            (a ? assetDetails(a) : "") +
            "<details><summary>执行记录</summary><pre>" +
            esc(JSON.stringify(j.attempts || [], null, 2)) +
            '</pre></details><div class="row">' +
            actions
              .map(
                ([k, v]) =>
                  '<button class="' +
                  (k === "approve" ? "primary" : "quiet") +
                  '" data-command="' +
                  k +
                  '">' +
                  v +
                  "</button>",
              )
              .join("") +
            (pet ? link(petPath(pet), "打开档案", "sub-link") : "") +
            "</div>",
        );
        for (const b of d.querySelectorAll("[data-command]"))
          b.onclick = () =>
            perform(b, async () => {
              await api("/jobs/" + j.id + "/" + b.dataset.command, {
                method: "POST",
              });
              close();
              notice("任务已更新");
              await refresh();
            });
      });
}
