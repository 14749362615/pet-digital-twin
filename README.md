# 栖野 · AI 宠物数字孪生

从真实猫狗照片建立专属数字档案，让宠物在像素住宅里自然生活。

栖野包含照片与资产管理工作室、AI 图像处理流水线和中文 Windows 客户端。每只宠物拥有独立身份、外观、动作版本与作息记录。上传照片后，可以逐步确认形象、生成多角度参考与动作，再把审核通过的宠物放入住宅、草地或果园。

![栖野 Windows 客户端中的猫狗住宅](apps/unity/Verification/home-habitat.png)

## 项目特色

- **从真实照片出发**。支持猫和狗，上传多角度照片，检查照片质量，记录毛色、花纹、脸型与体型等身份特征。
- **中文原生客户端**。在住宅底部直接添加宠物、选择本机照片和补充照片，通过真实照片头像找到自己的宠物。
- **宠物自主生活**。结合近期睡眠、饮食、饮水、活动量、昼夜节律和家具可达性，按权重选择下一段行为。
- **连续动作表现**。走向目标后衔接坐下、趴卧、蜷起与睡眠，支持醒来、舔爪、洗脸、进食、饮水和四向走动。
- **围绕宠物取景**。邻近宠物可同框观察，点头像平滑切换，支持全屋视角、自由移动和独立体型倍率调节。
- **保存长期经历**。保存位置、当前行为、预计结束时间和每只宠物独立的随机状态，支持离线推进与跨午夜休息。
- **资产可预览、审核与追溯**。保留来源照片、生成参考、提示词、动作版本、图集、逐帧时长及文件校验信息。
- **账户独立管理**。照片与生成资产按账户授权访问，世界保存采用版本检查和冲突合并。

## 快速体验

安装 Docker 和 Docker Compose v2，在项目目录执行：

```sh
docker compose up --build -d --wait
```

打开 [本地工作室](http://127.0.0.1:8000)，注册自己的账户。

项目附带虎斑猫「切尔西」与比格犬的公开样例，包括 **32 组已审核动作、206 帧动画**。用以下命令按提示输入刚注册的账户，即可导入样例：

```sh
docker compose exec api python scripts/sample.py
```

公开样例可直接使用，无需配置 AI 模型密钥。导入后，从工作室的「虚拟世界」下载 Windows 客户端，解压完整 ZIP 并运行 `PetHabitat.exe`，使用同一账户登录。

也可以直接下载仓库中的 [Windows 客户端 ZIP](apps/web/downloads/PetHabitat-Windows.zip)。本机服务地址为 `http://127.0.0.1:8000`。

## 建立自己的宠物

1. 在 Windows 客户端底部点「添加宠物」，填写名字，选择猫或狗，并上传照片。首张照片用于头像，宠物详情支持继续补充照片。网页「我的宠物」也可以建档和上传。
2. 进入「建模工作室」分析照片，确认身份特征，再生成并审核标准形象和四面参考图。
3. 在「动作实验室」选择动作及朝向，生成后预览动画，确认动作并发布。
4. 回到客户端刷新，选择宠物并「加入栖息地」，开始观察自然活动。

照片支持 JPEG、PNG 和单帧 WebP，每张最多 12 MiB，每只宠物最多保存 12 张。文件去重与建档请求重试由服务端处理。

### 配置 AI 服务

将 `.env.example` 复制为 `.env`，填写账户可用的模型标识：

```dotenv
OPENAI_API_KEY=your-api-key
OPENAI_VISION_MODEL=your-vision-model
OPENAI_IMAGE_MODEL=your-image-model
```

视觉理解模型通过 Responses API 分析照片，支持参考图的图像生成模型通过 Images Edits API 生成形象和动作。任务由独立 worker 执行，并保留审核与版本记录。

配置完成后重新执行：

```sh
docker compose up --build -d --wait
```

## 客户端操作

| 操作 | 使用方式 |
| --- | --- |
| 观察一只宠物 | 点底部头像或画面中的宠物 |
| 查看住宅 | 点「查看全屋」，用方向键或 WASD 平移，滚轮缩放 |
| 恢复宠物取景 | 点「回到宠物」 |
| 调整体型 | 选中宠物，拖动右侧「体型倍率」，可在 0.50–10.00 倍间调整 |
| 精细调整 | 使用「−0.01」「+0.01」，设置按宠物分别保存 |
| 管理场景与动作 | 点「更多」，切换住宅、草地、果园，控制自主活动和手动动作 |
| 指定走动目标 | 右键点击可到达的地面 |

右上角按本地时间显示 24 小时制时钟。钟点平滑影响行为概率，每只宠物会结合自身近期经历作出选择。

![猫狗同地面站姿](apps/unity/Verification/home-standing-scale.png)

## 技术组成

| 部分 | 技术与职责 |
| --- | --- |
| 网页工作室 | 原生 JavaScript ES Modules，管理账户、照片、身份、生成任务与资产 |
| API 服务 | Python、FastAPI、SQLite，提供鉴权、任务、资源与世界状态接口 |
| 后台任务 | 独立 Python worker，处理模型调用、切帧、对齐、质量检查与发布 |
| 动画流水线 | Pillow，输出 PNG 序列、图集、GIF 预览与版本化 JSON 清单 |
| Windows 客户端 | 团结引擎 1.11.2 / 2022.3.62t19，播放像素动画、模拟日常行为与住宅交互 |
| 部署 | Docker Compose，共享持久化数据卷 |

## 开发与验证

本机开发使用 Python 3.12 与 uv：

```sh
uv sync --frozen
uv run --frozen python scripts/dev.py
```

服务默认运行在 8000 端口。也可通过 `--port 8001` 启动独立开发实例。使用本地模型配置时执行：

```sh
uv run --frozen --env-file .env python scripts/dev.py
```

运行服务与浏览器测试：

```sh
uv run --frozen pytest -q
uv run --frozen playwright install chromium
uv run --frozen pytest tests/e2e_studio.py -q
```

使用团结引擎打开 `apps/unity`，或在 Windows PowerShell 中构建客户端：

```powershell
./apps/unity/scripts/editor.ps1 -Task test
./scripts/package-client.ps1 -Build
```

使用 `TUANJIE_EDITOR` 指定编辑器可执行文件。完整发行包可通过 `uv run --frozen python scripts/release.py` 生成。

## 工程导航

| 内容 | 入口 |
| --- | --- |
| 网页与服务 | [apps/web](apps/web) · [twin/server](twin/server) |
| AI 生成与动画处理 | [twin/generation](twin/generation) · [twin/pipeline](twin/pipeline) |
| Unity 工程 | [apps/unity](apps/unity) |
| HTTP 接口 | [接口文档](docs/api.md) |
| 客户端构建与自然行为 | [Unity 文档](docs/unity.md) |
| 美术与动画格式 | [生成说明](docs/generation-and-art.md) · [动画格式](docs/animation-assets.md) |
| 部署、数据与备份 | [部署说明](docs/operations.md) · [数据库](docs/database.md) |
| 样例来源与动画验收 | [样例说明](resources/samples/README.md) · [验收记录](docs/sample-qa.md) |

## 开源许可与致谢

项目原创代码采用 [MIT License](LICENSE)。公开照片、字体、生成美术及客户端依赖的来源和许可见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

欢迎提交 Issue 和 Pull Request，参与宠物行为、动画质量、客户端体验和生成流水线的改进。
