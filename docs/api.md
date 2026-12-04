# HTTP 接口

启动服务后访问 [Swagger UI](http://127.0.0.1:8000/api/docs) 可直接检查当前构建的请求类型、验证规则、可选字段与响应状态。机器可读规则位于 [OpenAPI JSON](http://127.0.0.1:8000/api/openapi.json)。

接口以 `/api` 为根。注册或登录返回短期会话的 bearer 令牌，同时为浏览器设置 HttpOnly Cookie。原生客户端将令牌放入 Authorization 头。私有照片、质量报告、图集和生成文件均由同一账户身份鉴权。

| 操作 | 接口 |
| --- | --- |
| 注册、登录、注销 | POST `/auth/register`、`/auth/login`、`/auth/logout` |
| 读写账户，修改密码 | GET/PATCH `/me`，POST `/me/password` |
| 新建、列表、编辑与清理宠物 | POST/GET `/pets`，GET/PATCH/DELETE `/pets/{id}` |
| 用首张照片建立宠物档案 | multipart POST `/pets/with-photo`，含 `name`、`species`、`file`、`request_id`。在同一账户下重试同一次提交可沿用请求号。 |
| 上传真实照片，查看检查结果 | multipart POST 或 GET `/pets/{id}/photos` |
| 客户端宠物头像 | GET `/pets/{id}/portrait`。返回该宠物第一张照片的 192×192 JPEG，按照片方向裁切，仅所属账户可读。暂无照片时返回 404。 |
| 读取或纠正身份档案 | GET/PATCH `/pets/{id}/profile` |
| 动作目录 | GET `/catalog?species=dog` |
| 创建生成任务 | POST `/jobs`，JSON 含 pet_id、kind、可选 action、direction、priority 和 idempotency_key |
| 导入开发工具生成的结果 | multipart POST `/pets/{id}/imports`，包含 kind 与 file，动作可指定 action、direction、rows、columns、frame_count |
| 生成历史、审核和恢复 | GET `/jobs` 或 `/jobs/{id}`，POST `/jobs/{id}/approve`、`reject`、`cancel` 或 `retry` |
| 发布记录及导出 | GET `/pets/{id}/assets`，GET `/assets/{id}/export`，POST `/assets/{id}/activate` |
| 客户端动态加载 | GET `/pets/{id}/manifest`，按其中 URL 读取单个动作清单和图集 |
| 世界状态 | GET/PUT `/world`；编辑者保存前以 If-Match 传入上次读取的 ETag，412 表示需要刷新 |
| 服务状态 | GET `/health` |

宠物列表、单个档案和建档响应中的 `habitat_status` 表示当前能否入住。已审核并生效的动画只要有一个从站姿开始，就返回 `ready`。其余宠物按照片情况分为 `needs_photo`（需要首张照片）和 `needs_standing_clip`（已有照片，仍需生成并发布从站姿开始的动作）。

首次照片建档使用 32 个十六进制字符的 `request_id`。同一账户携带相同请求号、名字、物种和照片重试，会取得同一宠物档案。复用请求号提交不同内容会收到 409。补传照片时，同一宠物下相同文件会返回已有记录。照片列表按上传顺序排列，客户端头像采用最先入档且仍保留的照片。

## 示例

新世界默认场景为 `home`，也支持 `meadow` 和 `orchard`。每个放置项除位置和朝向外，可携带版本化的 `routine` 对象。它保存宠物自己的随机序列、当前活动及其 UTC 起止秒数、已选目标、上次进食饮水时间和最近活动记录。布局编辑器可省略该字段。服务端保留已有作息，并对整个世界执行同一 ETag 并发检查。

完成注册、照片上传和身份审核后，按以下 JSON 提交动作请求。响应包含真实任务 ID。客户端轮询任务详情；AwaitingReview 时用返回的资产 ID 取得文件与质量报告，审核通过后才进入运行时清单。

```json
{"pet_id":"<your-pet-id>","kind":"animation","action":"walk","direction":"right","idempotency_key":"walk-right-review-1"}
```

原始文件、单帧 PNG、GIF、清单等下载 URL 由资产响应的 files 数组提供。客户端可校验 sha256。动画过渡和帧时序见[资产格式](animation-assets.md)。输入、审核、回滚和费用记录由[数据库设计](database.md)说明。

