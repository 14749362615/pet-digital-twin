# 栖野 · AI 动物数字孪生工作室

栖野将真实猫狗照片转为可长期保存的像素角色。网页工作室管理照片、身份档案、母图、四向参考和动作版本。Windows 客户端里，每只宠物根据近期经历、可用家具与本地昼夜节律在住宅中自主活动，也可以切换至草地和果园。

![Windows 客户端实拍，猫在窗边观察，比格犬回家后在蓝碗旁喝水](apps/unity/Verification/home-habitat.png)

## 启动工作室

安装 Docker Compose v2，进入工程根目录执行以下命令。初次启动会创建数据卷并迁移数据库。默认地址仅绑定本机。

```sh
docker compose up --build -d --wait
```

打开 [本地工作室](http://127.0.0.1:8000) 注册账户。服务状态见 [健康检查](http://127.0.0.1:8000/api/health)，接口和请求示例见 [交互式 API 文档](http://127.0.0.1:8000/api/docs)。

## 体验已审核样例

完成注册后，在工程目录运行以下命令，按提示输入刚创建的账户。此流程使用公开授权照片和本项目实际生成的图像，可在没有模型密钥的环境运行。命令会把猫和狗的已审核版本加入该账户，并校验重新处理得到的图集。

```sh
docker compose exec api python scripts/sample.py
```

在网页的「虚拟世界」页面下载 Windows 客户端，解压整个 ZIP 后启动 `PetHabitat.exe`，用同一账户登录。默认连接本机 8000 端口。美术样例包括 32 个已审核动作版本，共 206 帧，两只宠物均支持四向走动、进食和饮水。动作目录 v2 提供 37 个动作。[本地客户端压缩包](apps/web/downloads/PetHabitat-Windows.zip)

## 建立自己的宠物

1. 在 Windows 住宅底部点「添加宠物」，输入名字、选猫或狗，再选择真实照片提交。头像会出现在底部宠物栏，打开详情可补充照片。也可在网页「我的宠物」建档并上传照片。
2. 在「建模工作室」发起照片分析，在「生成记录」查看结果和无法确认的特征。确认身份后生成母图，再确认母图并生成四面参考。
3. 在「动作实验室」选择物种动作和朝向。完成的精灵图会经过切帧、对齐、检测和预览生成，进入审核。可以修复单帧、编排动作或切换已确认的历史版本。
4. 在「虚拟世界」选择场景和宠物，再在客户端载入。方向图和动作按已审核资产提供；新建或更新宠物后可以刷新客户端。

部署端自动生成需要在 `.env` 中配置 `OPENAI_API_KEY`、`OPENAI_VISION_MODEL` 和 `OPENAI_IMAGE_MODEL`，然后重新启动 Compose。复制 [.env.example](.env.example) 可获得配置清单。分析通过官方 Responses 接口发送照片，生成通过官方图像编辑接口发送照片与角色参考。照片分析与美术生成由独立 worker 执行。已经通过内置工具生成的图片可在工作室导入到同一处理链。

## 本地开发与测试

本机开发使用 uv、Python 3.12 和浏览器原生 ES 模块。前端由 API 同源提供服务，直接编辑 `apps/web` 即可。以下命令在工程根目录执行。

```sh
uv sync --frozen
uv run --frozen python scripts/dev.py
```

已建立 `.env` 时可使用 `uv run --frozen --env-file .env python scripts/dev.py`。默认端口 8000，可用 `--port 8001` 与 Compose 并行运行。服务和 worker 在终端退出时一并停止。

```sh
uv run --frozen pytest -q
uv run --frozen playwright install chromium
uv run --frozen pytest tests/e2e_studio.py -q
```

也可设置 `TWIN_BROWSER_CHANNEL=chrome` 复用已安装的 Chrome。浏览器验收会在独立临时目录启动 API 和 worker，实际操作注册、照片上传、审核、帧预览、下载及世界状态保存。Unity 使用团结引擎 1.11.2 / 2022.3.62t19。Windows 上从工程重建 ZIP 可执行 `./scripts/package-client.ps1 -Build`。

运行 `uv run --frozen python scripts/release.py` 可将源码、锁文件、公开样例、文档和已构建的 Windows 客户端打包到 `dist/animal-digital-twin-0.1.0.zip`。发行脚本按固定清单选取文件，个人数据和本机配置位于发行目录之外。

## 工程与交付说明

| 模块 | 实现或说明 |
| --- | --- |
| 网页、API、异步作业 | [网页工作室](apps/web)、[服务实现](twin/server)、[API 说明](docs/api.md) |
| 照片理解和图像生成 | [Provider 和提示词管理](twin/generation)、[美术规范与生成说明](docs/generation-and-art.md) |
| 帧提取、对齐、GIF 和导出 | [处理流水线](twin/pipeline)、[动画格式](docs/animation-assets.md) |
| 实时客户端、状态机和自然行为 | [Unity 工程](apps/unity)、[构建和联调说明](docs/unity.md) |
| 架构、存储与部署 | [架构决策](docs/architecture.md)、[数据库与迁移](docs/database.md)、[部署与备份](docs/operations.md) |
| 样例、审核和已知限制 | [来源与许可](resources/samples/README.md)、[逐动作验收](docs/sample-qa.md)、[交付验证](docs/verification.md) |

