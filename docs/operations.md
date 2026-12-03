# 部署、备份和恢复

## 运行环境

服务端使用 Python 3.12、SQLite WAL 和私有文件目录。容器内 API 与 worker 使用同一非 root 用户和持久卷。部署在单台机器上，卷需支持 SQLite 文件锁。容器通过专用 bridge 网络通信，仅 API 的端口发布到主机。运行时没有 Node 服务。Windows 客户端单独运行。

本机 uv 模式将数据写入 `TWIN_DATA_DIR`（缺省 `var`）。Docker 将其映射为 `/data`。迁移在 API 或 worker 初始化时按序、在事务中执行。多个 worker 可通过 `docker compose up -d --scale worker=2` 启动。每个进程一次执行一个作业。

## 部署配置

1. 复制根目录 `.env.example` 到 `.env`。在提供官方生成服务时，选择当前账户能够调用的图像输入和图像编辑模型，填写三个 `OPENAI_` 凭据与模型字段。该文件包含私密配置，仓库忽略它。
2. 在部署主机执行 `docker compose up --build -d --wait`。用 `docker compose ps` 确认两个进程通过健康检查。访问 `/api/health` 可查看数据库版本。
3. 在同一台电脑使用浏览器和 Windows 客户端时，默认地址是 `http://127.0.0.1:8000`。对外服务使用域名和 HTTPS 反向代理，保留原始 Host，启用 `TWIN_COOKIE_SECURE=1`，把服务根地址填入 Unity 登录框。代理应允许至多 25 MiB 的 multipart 请求。
4. 启动后注册自己的账户。容器重建会继续使用原卷。应用升级前备份，重新构建并检查健康状态和两只样例宠物的播放。

常规停机使用 `docker compose stop`。可用 `docker compose logs --tail=100 api worker` 查看执行阶段。官方请求 ID、所选模型和上游返回用量随作业归档。配置 `TWIN_REQUEST_COST_USD` 可以按请求种类记录运维估价，实际收费以提供方账单为准。

## 备份与恢复

备份覆盖数据库、照片、导入源文件及所有资产版本。备份命令在 SQLite 写锁内生成数据库快照并散列每个文件。请在停机窗口执行，以便所有外部文件也处于静止状态。归档包含私人照片和会话摘要，应限制读取权限。

本机部署可在工程根目录使用以下命令。恢复目标必须是尚不存在的目录，以保护当前数据。恢复会检查数据库完整性和每个文件的 SHA-256，再将新目录整体发布。

```sh
uv run --frozen python scripts/archive.py backup var habitat-backup.zip
uv run --frozen python scripts/archive.py restore habitat-backup.zip restored-data
```

Compose 可在容器内完成相同操作。以下 PowerShell 示例将归档写入独立文件夹；Linux 可把挂载参数改为 `"$PWD/backups:/archives"`。备份磁盘需有足够空间，并允许容器用户 12000 在此写入文件。

```powershell
New-Item -ItemType Directory -Force -Path backups | Out-Null
docker compose stop api worker
docker compose run --rm --no-deps -v "${PWD}/backups:/archives" api python scripts/archive.py backup /data /archives/habitat-backup.zip
docker compose start api worker
```

恢复时在新目录或独立的新数据卷中执行 restore，再将恢复后的目录挂载为 `/data`，用相应应用版本启动并验证登录、照片访问及已审核图集哈希。备份篡改、磁盘写满和目标目录冲突会使命令失败。客户端发行文件和部署密钥需另行保存。

## 故障排查

| 表现 | 检查或处理 |
| --- | --- |
| 浏览器无法连接 | 检查 compose 状态、端口占用、健康接口和 API 日志。Unity 的服务地址应使用服务根路径。 |
| 任务一直排队 | 检查 worker 进程、两端数据卷及队列的当前阶段。进程崩溃后过期租约可由新 worker 接管。 |
| 官方生成失败 | 展开作业详情检查错误。核对服务端凭据、账户模型权限、PNG 背景参数、网络和额度，随后重试该作业。 |
| 审核时报告输入已变化 | 源照片、已确认的身份或上游版本在排队期间更新了。基于当前版本提交新作业。 |
| 无法加入世界或请求的动作无法播放 | 确认拥有已审核 standing 起始动作。检查所选朝向、起止姿势及过渡资源，然后刷新客户端。 |
| 上传失败 | 单张照片支持静态 JPEG、PNG、WebP，最短边至少 32 像素，上限 12 MiB 和 1600 万像素；每只宠物最多 12 张。 |
| 资产有错位、白边、裁切或动作错误 | 在网页查看质量报告、原始图和逐帧预览，驳回或修复相应版本。 |
| 本机 HTTP 无法保持登录 | 本地 HTTP 配置使用 `TWIN_COOKIE_SECURE=0`。公网 HTTPS 部署应启用安全 Cookie。 |

