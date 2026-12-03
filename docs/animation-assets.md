# 动画资产格式与导入

同一条流水线可读取规则 PNG/WebP 网格、GIF，或一组画布尺寸一致且文件名以唯一序号结尾的 PNG。GIF 自带的逐帧时长会优先采用。网格按从左到右、从上到下读取，非整除尺寸的边界按四舍五入计算。动作默认格数和时长来自版本化动作表。最多接受 64 帧；单个图像限制为 32 MiB 和 16,777,216 像素，GIF 与 PNG 序列累计解码限制为 40,000,000 像素。

```powershell
uv run python -m twin.pipeline resources/samples/beagle/sources/jump-right.png var/example-jump --pet-id sample-dog --species dog --action jump --direction right --reference resources/samples/beagle/master.png
```

输出位置应为新建或空目录。可使用 `--columns`、`--rows`、`--frame-count` 指定其他网格尺寸。命令行输出供离线处理及审查，工作室须通过所有者身份验证的导入入口才能发布相应资产。

## 文件与坐标

每个版本保存原始生成图或帧序列、归一化 PNG 帧、`atlas.png`、`preview.gif`、`quality.json` 和 `manifest.json`。元数据记录来源类型、宠物和动作标识、版本、朝向、循环次数、逐帧时长、地面高度、位移、允许接续的动作、各文件 SHA-256，以及每帧的图集矩形、来源裁切框、缩放后位置和离地高度。服务端另存一份 `generation.json`，用于追溯生成过程。

PNG 原点位于左上。矩形 `[x, y, width, height]` 以像素计，帧在图集中按行排列。`groundLine=112` 和 `pivotY=0.125` 指向 128 × 128 画格中的同一条基准线，Unity 的纵坐标原点位于底部。`distancePerCycle` 是完整帧序列的世界位移，`pixelsPerUnit=128`。动画时长以整数毫秒计。`loopCount=0` 表示持续循环，单次及过渡动作完成后由状态机选择下一姿势。

## 处理规则

处理器保留已存在的透明边缘。纯色底图按颜色差识别外缘，并仅去除与画格外部连通的背景。动作图中的细长地面参考线在同一高度重复出现时可自动去除，处理过的帧序号写入报告。整段动作共用一次缩放，再将脚掌与地面对齐；跳跃按原始帧间的相对高度保留位移。已批准的姿势参考帧可约束新动作首帧的缩放。最近邻采样保留像素边缘。

空白帧、无效尺寸、错误原始文件或超过解码限制会阻止发布。可疑裁切、重复帧、色板偏差、水平抖动及循环接缝变化会写入报告。预览以受限色表编码为 GIF，PNG 图集保留完整 RGBA 供 Unity 播放。在服务端，文件先进入等待审核的候选版本，所有者确认后才会成为运行时可见的动画。
