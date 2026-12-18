# 基米天堂 VRChat 地图技术架构与后端联动规格

> **对应产品规格**：[`docs/spec.md`](./spec.md)  
> **适用仓库**：独立 Unity 工程（`hachimi-world-vrchat`）+ `hachimi-world-website`（Cloudflare Worker） / `hachimi-world-server`  
> **目标平台**：VRChat PC (Windows) + Quest / Android 双端

---

## 1. 核心约束与总体架构

VRChat（Udon / UdonSharp）的联网能力有几条必须从第一天绕开的硬约束：
1. **禁止动态拼接 `VRCUrl`**：所有外部请求 URL 必须在 Unity 编辑器序列化进场景（或由玩家在 `VRCUrlInputField` 手动粘贴）。
2. **`VRCImageDownloader` 仅支持 PNG / JPEG**（最大 2048×2048），**不支持 WebP**。而当前 `hachimi-world-server/src/web/routes/publish.rs` 上传封面时统一转成了 `images/cover/{sha1}.webp`。
3. **音频格式双端差异**：当前 `hachimi-world-server/src/audio/mod.rs` 接受 `mp3`、`aac`（原容器后缀存为 `.aac`）和 `flac`。VRChat 的 AVPro Video 在 PC（MediaFoundation）与 Quest（Android ExoPlayer）上对 `mp3` 最稳，对裸 `.aac` 与 `.flac` 存在兼容风险。
4. **单人下载节流**：VRChat 对 `VRCStringDownloader` / `VRCImageDownloader` 有限频（约每 5 秒窗口限制高频并发请求），不能进房瞬间同时发 20 个图片请求。

基于以上约束，采用 **「固定槽位代理网关（Slot Proxy）」** 架构：

```mermaid
flowchart LR
    subgraph Client["VRChat 地图 (UdonSharp)"]
        CM["ChartManager\n(预置 20 组固定 VRCUrl)"]
        VW["VinylWall × 20\n(实体黑胶 Pickup)"]
        TT["TurntableSync\n(唱机吸附 + 全房同步)"]
        VP["ProTV / VizVid\n(AVPro + AudioLink)"]
        RT["RadioTuner\n(预留 FM 直播流)"]
    end

    subgraph Edge["/vrc/* 固定槽位网关 (Cloudflare Worker / Server)"]
        J["GET /vrc/chart.json\n(10 分钟边缘缓存)"]
        C["GET /vrc/chart/{0..19}/cover.jpg\n(WebP → 512x512 JPEG)"]
        A["GET /vrc/chart/{0..19}/audio\n(302/代理到兼容音频)"]
        R["预留: /radio/vrc/{ch}/live.m3u8\n& /now.json (#1603)"]
    end

    subgraph Origin["基米天堂现有后端与存储"]
        API["api.hachimi.world\n/song/hot/weekly"]
        R2["storage.hachimi.world\n(R2: songs/*, images/cover/*)"]
    end

    CM -->|VRCStringDownloader| J
    CM -->|VRCImageDownloader 串行节流| C
    TT -->|选中槽位 index| VP
    VP -->|播放固定槽位 URL| A
    RT -.对接 #1603.-> R

    J --> API
    C --> R2
    A --> R2
```

---

## 2. `/vrc/*` 固定槽位网关接口规格

### 2.1 部署位置选择
优先挂载在 **`hachimi-world-website` 的 Cloudflare Worker**（路径 `https://hachimi.world/vrc/*`）或独立子域 `https://vrc.hachimi.world/*`，原因：
- 现有 `hachimi-world-website/worker/index.js` 已经用 Worker 代理 `api.hachimi.world` 与 `storage.hachimi.world`（如 `/song/*` 和 `/sitemap/*`），可直接复用 Cloudflare 边缘缓存（`cacheTtl: 600`），几乎不给 2C 2.5G 的 `hachimi-world-server` 增加额外流量。
- 涉及媒体格式转码（WebP → JPEG、非 MP3 音频转码）的部分，按 2.4 节策略择一落地。

### 2.2 固定槽位 URL 清单（在 Unity 中预填一次，永久生效）

| 路径 | 用途 | 消费方式 | 缓存策略 |
|---|---|---|---|
| `GET /vrc/chart.json` | 本周热榜 Top 20 轻量元数据 | `VRCStringDownloader` | `public, max-age=300` |
| `GET /vrc/chart/{slot}/cover.jpg` | 第 `slot`（`0`~`19`）位曲目的 512×512 JPEG 封面 | `VRCImageDownloader` | `public, max-age=600` |
| `GET /vrc/chart/{slot}/audio` | 第 `slot`（`0`~`19`）位曲目的音频流地址 | ProTV / VizVid（AVPro） | `302 Found`（短缓存 300s）或带 Range 代理 |
| `GET /vrc/contributors.json` | 开源贡献者与精选创作者名单（纯文本） | `VRCStringDownloader` | `public, max-age=3600` |

> **关键约束**：`slot` 固定为 `0..19` 共 20 个，保证 `chart.json` 中 `items[i]`、`/vrc/chart/{i}/cover.jpg`、`/vrc/chart/{i}/audio` 在同一个热榜快照窗口内严格对齐。

### 2.3 `GET /vrc/chart.json` 响应结构

为减小 Udon JSON 解析开销（`VRCJson.TryDeserializeFromJson`）和内存占用，严格裁剪不必要字段（不传大段歌词与冗余对象）：

```json
{
  "version": 1,
  "updated_at": "2026-12-15T04:00:00Z",
  "chart_title": "本周热榜",
  "items": [
    {
      "slot": 0,
      "id": 12345,
      "display_id": "JM-ABCD-001",
      "title": "曲目标题",
      "artist": "神人昵称",
      "origin_title": "原曲名（无则空字符串）",
      "duration_secs": 185,
      "play_count": 12800,
      "like_count": 960,
      "tags": ["原教旨", "乖猫"],
      "audio_format": "mp3",
      "cover_rev": "a1b2c3d4"
    }
  ]
}
```

- `cover_rev`（封面 URL 或 sha1 的短哈希）：供 Udon 判断是否需要刷新封面（比如定时重新拉榜时，只有 `cover_rev` 变化才重下封面）。

### 2.4 媒体兼容性必解项（来自后端源码核验）

#### 坑 1：封面为 `.webp`，但 VRChat `VRCImageDownloader` 仅支持 JPEG / PNG
- **现状**：`hachimi-world-server/src/web/routes/publish.rs` 将封面统一压成 `1024×1024 WebP`。
- **方案 A（推荐，零额外 CF 付费）**：在 `hachimi-world-server` 定时任务或 `/vrc/` 缓存层中，利用项目已引入的 Rust `image` crate，将本周热榜 Top 20 的封面缩放转码为 **512×512 JPEG（质量 82，单张 ~40–60 KB）**，缓存至 R2 `vrc/covers/{sha1}.jpg`（20 张总共仅 ~1 MB，命中后永久复用，不再重复计算）。
- **方案 B（零服务端改动）**：若 `hachimi.world` 的 Cloudflare 账号已开通 Image Transformations，可在 Worker 中直接 `fetch(coverUrl, { cf: { image: { format: 'jpeg', width: 512, height: 512, fit: 'cover', quality: 82 } } })`。

#### 坑 2：曲库包含 `mp3` / `aac` / `flac`，Quest 端 AVPro 兼容性不均
- **现状**：`hachimi-world-server/src/audio/mod.rs` 按编解码器保存为 `.mp3`、`.aac` 或 `.flac`。
- **M0 验证项**：在 Windows PC 与 Quest 真机上，用 ProTV / VizVid 分别实测 `storage.hachimi.world` 里的真实 `.mp3`、`.aac`、`.flac` 样本以及 `302 Found` 跳转是否都能稳定播。
- **兜底方案**：
  - **MVP 极速版**：`/vrc/chart.json` 从 `/song/hot/weekly` 的 Top 50 中过滤出已验证 PC+Quest 双端可播的格式（优先 `mp3`）填满前 20 个槽位，零转码成本。
  - **完整版**：当有非 MP3 曲目进入 Top 20 时，后台按需转一份 192kbps MP3（顺便应用已入库的 `gain_db` 响度均衡！）缓存到 R2 `vrc/audio/{song_id}.mp3`，20 首仅占 ~80 MB。

---

## 3. UdonSharp 客户端系统设计

所有脚本遵循「单一职责 + 低频同步 + Quest 友好」原则：

### 3.1 模块划分

| 脚本 | 职责 | 网络同步方式 |
|---|---|---|
| `ChartManager` | 进房拉取 `/vrc/chart.json`，解析后分发给 20 张 `VinylRecord`；按队列每隔 **0.5~1.0 秒** 串行下载 1 张封面（避免触发 VRChat 限流），下载失败则保留默认黑胶占位图。 | 纯本地只读拉取，无需同步 |
| `VinylRecord` | 挂在每张实体黑胶上（`VRCPickup` + `VRCObjectSync`）。持有 `slotIndex`、封面材质槽、抓取时显示悬浮信息卡；被松手放置后超过 60 秒未上盘可自动归位回墙（防止被扔出地图）。 | `VRCObjectSync`（仅物体位置） |
| `TurntableController` | 唱机触发区（`OnTriggerEnter`）。检测到 `VinylRecord` 靠近时吸附到唱盘、触发唱臂动画与旋转，并将 `activeSlot`（`0..19`）与 `playbackMode`（`Chart` / `CustomUrl` / `Radio`）同步给全房。 | `[UdonSynced]` Manual Sync |
| `PlayerBridge` | 封装 ProTV 3 / VizVid 的播放控制，监听 `TurntableController` 状态变化，调用对应固定 `VRCUrl` 播放；驱动大屏 UI（歌名、神人、原曲、进度）与 AudioLink 音频源。 | 由播放器框架自身同步进度 + Manual Sync 状态 |
| `SoundboardPad` | VR 古基语打击垫（8~16 键）。按下触发 `SendCustomNetworkEvent(All, ...)` 播放本地打包的轻量 OGG/WAV 切片，内置 0.15s 防抖与**玩家本地一键静音开关**（不干扰只想听歌的人）。 | NetworkEvent（轻量无状态） |
| `EnvironmentController` | 镜子多档开关（关 / 低清 / 高清 / 透明）、三套灯光氛围预设（深夜 / 雨夜 / 午后）、雨声白噪音滑杆、阁楼音频衰减触发区。 | 纯本地状态（不互相抢设置） |
| `RadioTuner` | 预留复古收音机交互：旋钮切换频道、播放调频白噪音、后续接入 `#1603` 落地的固定 HLS 直播流 URL。 | `[UdonSynced]` `activeChannel` |

### 3.2 状态同步与迟到玩家（Late-Joiner）处理
- **同步模式**：核心业务脚本一律使用 `BehaviourSyncMode.Manual`，仅在切歌、切模式、切频道时调用 `RequestSerialization()`，避免每帧无意义带宽消耗。
- **权限移交**：任意玩家把黑胶放上唱机时，调用 `Networking.SetOwner(Networking.LocalPlayer, turntable.gameObject)` 拿取所有权并广播新 `activeSlot`（可加房主/Master 锁定开关，防恶意捣乱）。
- **迟到玩家进房**：
  1. 自动收到当前 `[UdonSynced] activeSlot`、`playbackMode` 与播放器同步时间戳；
  2. `ChartManager` 拉完 `chart.json` 后，立刻根据 `activeSlot` 渲染大屏信息和当前唱盘封面，同时播放器自动跳到当前播放进度。

---

## 4. 与 `[#1603] FM 电台` 的接口预留约定

电台直播流方案（Astral `#1603`）已完成调研并归档暂存（`IDLE`），详见主工作区 `docs/specs/radio/README.md` 与 `docs/specs/radio/history/2026-12-14-vrchat-stream-bridge-evaluation.md`（待 `feat/radio` 验收合入且本地图推进到位后再拍板实施）。地图开发**无需等待电台流上线**，按以下归档口径预留解耦接口即可：

1. **直播流规格与固定地址**（MVP 先跑 **1 个主力频道**，编辑器仍预留 3 个频道槽位便于后续无更新扩展）：
   - `https://radio.hachimi.world/radio/vrc/ch0/live.m3u8`（主力频道；另预留 `ch1` / `ch2`）
   - 推流编码：**HLS (`.m3u8` + 8~10s `.ts`)**，**640×360 @ 2~4fps H.264 静态图卡（含封面/歌名/原曲/`hachimi.world` 水印）+ AAC-LC 48kHz 128kbps**，兼顾 PC + Quest AVPro 稳定性与任意外房播放器直出画面。
   - 大型活动日/神人 Live 专场预留切换 **VRCDN** 或同地址源切换。
2. **电台实时元数据与封面直出（无 301/302 重定向）**：
   - `https://radio.hachimi.world/radio/vrc/ch0/now.json`
   - `https://radio.hachimi.world/radio/vrc/ch0/now-cover.jpg`（服务端直出转码后的 JPEG）
3. **20~30 秒直播延迟对齐策略**：
   - 为压低 R2 写入费用，HLS 分片采用 8~10 秒，端到端直播延迟约 **20~30 秒**。
   - `RadioTuner` 渲染 3D 收音机小屏/大屏时，**不得直接展示实时时间表当前项**，应优先读取 `now.json` 中服务端按直播流播放进度计算好的 `live_now` 字段（或消费端按约定的延迟偏移量展示），避免 3D 封面/歌名比实际声音早切 20 秒；电台模式下的视频画面本身与音频天然 0 延迟对齐。
4. **域名白名单提醒**：
   - `hachimi.world` 不在 VRChat 官方内置白名单，地图入口与收音机/唱机加载失败提示面板需明确引导玩家开启 **`Allow Untrusted URLs`**。

---

## 5. Unity 工程仓库与协作规范

建议在 GitHub `HachimiWorld` 组织下新建独立仓库 `hachimi-world-vrchat`：

- **Unity 版本**：`2022.3.22f1`（VRChat 当前官方指定版本，通过 VCC 安装并勾选 `Android Build Support`）。
- **Git LFS 必备追踪后缀**：`*.fbx`, `*.blend`, `*.png`, `*.jpg`, `*.tga`, `*.psd`, `*.exr`, `*.hdr`, `*.wav`, `*.ogg`, `*.mp3`, `*.unitypackage`, `*.lighting`, `*.asset`（注意 `.lighting` 烘焙贴图体积大，也可按需 ignore 本地临时烘焙或走 LFS）。
- **目录约定**：
  ```text
  Assets/
  ├── _HachimiWorld/
  │   ├── Scenes/          # MainLounge.unity (主场景), WhiteboxTest.unity (白模测试)
  │   ├── Scripts/         # UdonSharp 脚本 (ChartManager, VinylRecord, Turntable...)
  │   ├── Prefabs/         # VinylRecord, Turntable, SoundboardPad, RadioTuner, Props
  │   ├── Materials/       # Hachimi 品牌色材质、AudioLink 材质
  │   ├── Audio/           # 古基语打击垫切片、白噪音、道具音效
  │   └── UI/              # 大屏 Canvas、唱片悬浮卡、控制台 UI
  ├── ThirdParty/          # 改造用场景底子资产（保持独立目录，方便升级或替换）
  └── Packages/            # 由 VCC (vpm-manifest.json) 管理，不手动塞进 Assets
  ```
- **跨机开发流（macOS ↔ Windows）**：
  - 后端 `/vrc/*` 接口与文档在当前 workspace（macOS/Windows 均可）开发；
  - Unity 工程在 Windows 本机运行，并通过 Antigravity 的 **Remote Control**（`antigravity.google`）随时在 macOS 端远程指挥与审查进度。
