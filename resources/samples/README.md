# 公开样例与生成记录

此目录只包含有再分发许可的示例照片和本项目为两只真实动物制作的开发素材。个人账户上传的照片保存在私有数据卷。

| 样例 | 摄影者 | 原始照片与授权 |
| --- | --- | --- |
| Chelsea，虎斑猫 | Stefan van der Walt | [scikit-image 对照片及 CC0 授权的说明](https://scikit-image.org/docs/0.25.x/api/skimage.data.html#skimage.data.cat) |
| Beagle，比格犬 | Karen Arnold | [Beagle-dog.jpg 文件与 CC0 授权](https://commons.wikimedia.org/wiki/File:Beagle-dog.jpg) |

各目录中的 `photo.*` 为原照片，`analysis.json` 记录本次开发会话中对真实照片的观察和无法确认的信息。母图、四面参考和动作原图使用 Codex 内置 GPT Image 生成。完整提示词和输入顺序保存在各自的 `provenance.json`。内置工具未返回具体模型版本或账单用量。

`sources/` 存放送入流水线的原始动作图。`motions/` 下每个目录包含逐帧 PNG、图集、动画 GIF、清单、哈希及质量报告。`qa.json` 指定样例导入脚本允许发布的动作。各样例有独立审核记录。用户为自己的动物生成母图和动作时，需要在自己的账户中确认。

[动画验收记录](../../docs/sample-qa.md)

