# 基米黑胶唱片行 · Hachimi Vinyl Lounge

[![Code License: AGPL-3.0](https://img.shields.io/badge/Code_License-AGPL--3.0-blue.svg)](./LICENSE)
[![Asset License: CC BY-NC-SA 4.0](https://img.shields.io/badge/Asset_License-CC_BY--NC--SA_4.0-orange.svg)](./LICENSE-ASSETS)
[![VRChat World](https://img.shields.io/badge/VRChat-Launch_World-00C2FF.svg)](https://vrchat.com/home/world/wrld_0e605688-f0e5-47ca-9a08-9e43e9904c43/info)

**基米天堂（[hachimi.world](https://hachimi.world)）** 官方开源 VRChat 音乐听歌房地图工程：**基米黑胶唱片行 · Hachimi Vinyl Lounge**。

- **在 VRChat 中游玩**：[打开世界页面](https://vrchat.com/home/world/wrld_0e605688-f0e5-47ca-9a08-9e43e9904c43/info)（进房后请在 VRChat 设置中开启 **`Allow Untrusted URLs`** 以正常播放音乐）
- **Unity 版本**：`2022.3.22f1`（VCC Worlds 工程，面向 PC & Quest/Android 跨平台优化）

## 核心特性

- **实时多频道黑胶墙**：接入 `api.hachimi.world/vrc/*`（本周热榜 / 实时推荐 / 最新发布），采用 A/B/C/D 四组 80 槽环形缓冲与直连 R2 JPEG 封面，支持刷新换批零串歌。
- **实体黑胶仪式感与点播**：拿起黑胶放上唱机触发落针/换碟动画、全站 8 槽真随机抽歌、自由 URL 点歌台、`replay_gain` 响度均衡。
- **AudioLink 实时音频可视化**：吧台 20 段 VFD 频谱灯柱、电子管功放 VU 表与律动光效。
- **沉浸空间与氛围系统**：一楼听歌客厅 + 半开放二楼阁楼 + 隐藏「404 哦马基立，页面没路多」彩蛋房；支持本地切换「深夜酒馆 / 雨夜黑胶 / 午后阳光 / 关灯」氛围与多档位落地窗镜。
- **丰富互动小道具**：4×4 哈基米/曼波打击垫、吧台小个子本地增高踏台、同步吧台按铃、深夜求签、圣诞树 4 色灯效、可交互咖啡/饮品、荧光画笔、2F 观星望远镜与沙漏。

## 本地运行与二次开发

### 1. 环境准备

1. 安装 **Git LFS** 并克隆本仓库（建议使用无中文短路径）：
   ```powershell
   git lfs install
   git clone https://github.com/HachimiWorld/hachimi-world-vrchat.git D:\Projects\hachimi-world-vrchat
   ```
2. 安装 **[VRChat Creator Companion (VCC)](https://vcc.docs.vrchat.com/)** 与 **Unity `2022.3.22f1`**（如需打 Quest/Android 包请勾选 **Android Build Support**）。
3. 在 VCC 中点击 **Add Existing Project**，选择本仓库内的 `unity/` 目录；VCC 会根据 `unity/Packages/vpm-manifest.json` 自动还原 VRChat SDK、UdonSharp、AudioLink、ProTV 3 与 VRWorldToolkit。
4. 用 Unity 打开工程，加载场景 `Assets/_HachimiWorld/Scenes/MainLounge.unity`，即可使用 **ClientSim** 或 **Build & Test** 本地试玩。

### 2. 替换为你自己的音乐后端（可选）

所有外部 `VRCUrl` 均集中定义在 [`MainLoungeSceneGenerator.cs`](./unity/Assets/_HachimiWorld/Scripts/Editor/MainLoungeSceneGenerator.cs) 顶部：

```csharp
private const string API_BASE = "https://api.hachimi.world";
private const string COVER_BASE = "https://storage.hachimi.world";
```

修改上述两行后，在 Unity 菜单栏运行 **`Hachimi World → Rewire Scene VRCUrls to Current API_BASE & COVER_BASE`** 即可一键重序列化场景内全部 Udon `VRCUrl`（无需重新烘焙光照）。

> 若你将改造后的地图发布到 VRChat **Public（公开房）**，请记得在 VRChat 官网该世界的 **Video Player Allowed Domains** 中加入你的音频与媒体域名。

### 3. 官方维护者上传配置（本地忽略）

仓库内默认不绑定任何 `PipelineManager` Blueprint ID，避免二次开发者上传时冲突。若为官方维护者更新既有世界，可在本地（已加入 `.gitignore`）创建 `.local/world_id.txt` 写入目标 `wrld_...` ID，或设置环境变量 `HACHIMI_VRC_WORLD_ID`。

## 文档索引

- **产品规格与空间设计**：[`docs/spec.md`](./docs/spec.md)
- **UdonSharp 架构与 `/vrc/*` 接口契约**：[`docs/tech-integration.md`](./docs/tech-integration.md)
- **第三方资产与开源声明**：[`THIRD_PARTY_LICENSES.md`](./THIRD_PARTY_LICENSES.md)

## 开源许可证（双许可）

本仓库采用 **代码 / 美术双许可** 结构：

- **源代码、UdonSharp 脚本、Shader 与文档**（`unity/Assets/_HachimiWorld/Scripts/`、`Shaders/`、`docs/` 等）：基于 **[GNU Affero General Public License v3.0 (AGPL-3.0)](./LICENSE)** 开源。
- **原创 3D 模型、场景布局、贴图、材质与原创音频**（`unity/Assets/_HachimiWorld/Scenes/`、`Models/Hero/`、`Textures/`、`Audio/` 等）：基于 **[Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International (CC BY-NC-SA 4.0)](./LICENSE-ASSETS)** 许可——欢迎学习、非商业改造与署名共享，禁止任何形式的商业转卖。
- **品牌标识除外**：**基米天堂 / Hachimi World** 名称、3D 品牌标识、官方宣传海报与世界封面图保留所有权利（All Rights Reserved），请勿用于冒充官方地图或商业用途。
- **第三方免费资产与社区共创署名**：Poly Haven（CC0 1.0）、霞鹜文楷 Lite（SIL OFL 1.1）、2F 望远镜彩蛋插画（**@W溶于水W**）及 VPM 依赖包详见 [`THIRD_PARTY_LICENSES.md`](./THIRD_PARTY_LICENSES.md)。
