# SimpleMap (Unturned 原生双端小地图与世界地图增强)

![SimpleMap Cover](cover.jpg)

> **当前版本**：`v1.1.0` (`1.1.0.0`) · **作者**：`ChenXY` · **开源协议**：`GNU GPL-3.0`  
> **模块角色**：`Both_Optional`（客户端 + 专用服单 DLL 原生双端，零 Harmony / 零 BepInEx / 零第三方依赖）

SimpleMap 是一款轻量、高性能的 Unturned 原生 C# Module（纯 `IModuleNexus`），带来类 Minecraft 地图模组的现代导航体验，与原版 `M` 键世界地图深度融合，并在 `v1.1.0` 全面支持**单人模式**与**专用服务器（U3DS）联机权威管控**。

---

## 核心特性

### 1. HUD 角落小地图（Minimap）
- 默认右上角圆形，支持 **圆形 / 方形**、6 个屏幕锚点、锁北 / 随视角旋转、卫星图（`Map.png`）/ 纸质海图（`Chart.png`）切换。
- 可调小地图尺寸（`64–640px`）、玩家方向箭头大小、不透明度、N/E/S/W 方位标、透明描边坐标（X/Z/Y）与最近地名显示。
- **地图边界外防拉伸渲染**：走出真实 `[0,1]` 地图区域后不再拉伸边缘像素，改为随玩家同步平移旋转的深色战术坐标网格与清晰边界线。
- **快捷键与智能显隐**：支持自定义快捷键（默认 `[` 缩小、`]` 放大、`\` 切圆/方）与方向键微调；开镜、望远镜、暂停、打开世界地图或退回主界面时自动隐藏。

### 2. 原版 `M` 键世界地图（World Map）深度增强
- **宽屏无畸变视口**：解除原版窄竖条截断限制并保持 1:1 真实宽高比，缩放上限提升至 `10x`。
- 支持鼠标滚轮缩放、可选免 GPS/海图查看、`Shift + 右键` 快速打点（自动快照并还原原版队伍标点，互不干扰）。
- **底部实体快捷开关栏**：一键切换路径点、空投、僵尸、动物、载具、玩家/NPC 显示，大小地图实时同步；右侧新增原生风格 **「路径点」** 与 **「地图配置」** 双页签。

### 3. 纵深地图（洞穴 / 地铁 / 室内）双引擎
- 支持 **自动（地下/室内自动切换）/ 常开 / 关闭**，可调绘制半径 `DepthRangeMeters`（`30–400m`，默认 `120m` = `240×240m`），地表静态图期间 100% 休眠零开销：
  - **方案 1：限频正交 Y 轴切片相机（`Camera`）**——小地图 `256×256` / 世界地图 `512×512`，帧间平滑 UV 平移，暗洞自动补光。
  - **方案 2：CPU 分帧战术声呐扫描（`Sonar`）**——小地图 `64×64` / 世界地图 `128×128`，零额外 GPU 渲染通道，高度/材质伪彩与墙体轮廓描边。
- **世界地图原生三态切换**：右下角「纸质海图 / 卫星地图」之外新增独立 **「纵深地图」**，内置引擎热切换、`切层 - / 自动层 / 切层 +`（`±3m` 步进透视楼层）及室内地板精准打点；室内/洞穴低切时自动启用雷达楼层高度分级（`<=4m` 高亮、`4–16m` 变暗缩小、`>16m` 隐藏）。

### 4. 空投事件全流程追踪（单人 + 专用服全图权威同步）
- 实时绘制运输机虚线航线（前方高亮、已飞过变淡）、实时飞机图标、降落中/已落地空投箱图标与双波段向外辐射脉冲信号环；箱子被摧毁或超时后自动清除。
- 联机模式下由服务端统一追踪全图三阶段空投并低带宽同步（无空投时 0 带宽待机），突破原版客户端 `256m` 障碍物裁剪盲区与中途进服缺失问题。

### 5. 路径点、服务器公共地标（POI）、死亡点与权威安全传送
- **分服隔离持久化**：单人模式沿用 `waypoints/waypoints_<Map>.json`，联机模式自动按服务器隔离存放于 `waypoints/servers/<ServerScopeId>/waypoints_<Map>.json`。
- **路径点与 3D 标点**：支持搜索、分组/颜色、收藏、行内重命名与改分类、一步撤销、自动记录最近死亡点，以及在 `Canvas.willRenderCanvases` 同步投影的无晃动 3D 世界距离标。
- **服务器公共地标（Server POI）**：服主通过指令添加公共地标（如安全区/主城），自动安全分片下发至客户端只读展示与定位。
- **单点权威安全传送**：统一校验权限、独立冷却、交火战斗保护、载具/死亡状态、地图边界与服务端地标坐标防篡改，落点自动进行多层地面射线安全解析并反馈结果横幅。

### 6. 原生双端联机管控与「原版服自动静默」
- **零侵入原版客户端**：服务端仅向完成握手的 SimpleMap 客户端发包，未安装本 Mod 的原版玩家零收包、零报错、正常游玩。
- **无服务端自动静默（Vanilla Safe Fallback）**：客户端连入**未安装 SimpleMap 服务端的远端服务器**（或握手超时 / 服务端 `Enabled: false`）时，自动静默除「`M` 键世界地图宽屏布局 + 滚轮缩放修复」外的全部功能（隐藏小地图、快捷栏、纵深、雷达、空投、3D 标点与路径点），严守联机公平。
- **内置 4 套服务端策略预设**（`server_config.json`，默认偏保守防透视 `PVP_Fair`）：

| 预设 | 适用场景 | 核心策略摘要 |
| :--- | :--- | :--- |
| **`PVP_Fair`（默认）** | 公平 PVP / 生存服 | 遵守原版 GPS/海图道具；仅同队玩家 + NPC（上限 `80m`）；关僵尸/动物/载具/全图雷达；空投仅同步飞机航线；小地图纵深限地下且 `<=60m`、关世界地图纵深；关闭传送 |
| **`PVE_Coop`** | PVE / 好友合作服 | 放开雷达（上限 `200m`）与全图雷达；全阶段空投同步；开放大小地图纵深（上限 `240m`）；开放服务器公共地标传送（`ServerPoiOnly`，冷却 `60s`） |
| **`Hardcore`** | 硬核拟真服 | 仅保留大地图布局与滚轮缩放修复；禁用小地图、全部雷达、空投、纵深、路径点与传送 |
| **`Custom`** | 完全自定义 | 以 `server_config.json` 中全部 27 项细粒度配置为准 |

- **原生管理员指令（`Commander`）**：支持专用服控制台与游戏内管理员执行：
  - `smap status` — 查看当前策略预设、已握手客户端数、POI 与空投状态
  - `smap reload` — 热重载 `server_config.json` 与 `server_waypoints` 并立即广播到在线客户端
  - `smap preset <pvp|pve|hardcore|custom>` — 一键切换策略预设、保存并实时推送全服
  - `smap poi list` / `smap poi add <名称> [x z] [true|false] [#颜色]` / `smap poi del <名称或ID>` — 实时管理公共地标
- **完整双语 Schema**：附带 `config.schema.json`（37/37）与 `server_config.schema.json`（27/27），兼容 **ModuleManager** 在游戏主界面可视化编辑。

---

## 安装方法

下载最新 **`SimpleMap-v1.1.0.zip`** 并解压得到 `SimpleMap` 文件夹（包含 `SimpleMap.dll`、`SimpleMap.module`、`config.json`、`config.schema.json`、`server_config.json`、`server_config.schema.json`）：

### 单人模式 / 联机客户端
1. 将 `SimpleMap` 文件夹复制到：
   ```text
   <Unturned安装目录>\Modules\SimpleMap\
   ```
2. 在 Steam 启动游戏时选择 **「Play without BattlEye」** 即可生效。
   > 说明：连入未安装 SimpleMap 服务端的服务器时会自动进入静默降级模式（仅保留大地图宽屏与滚轮修复）；游玩开启 BattlEye 的官方服时游戏会自动跳过本地 Module，无需卸载。

### 专用服务器（U3DS）
1. 将同一个 `SimpleMap` 文件夹复制到：
   ```text
   <U3DS安装目录>\Modules\SimpleMap\
   ```
2. 启动服务器即可自动加载无头服务端模块并按 `server_config.json`（默认 `PVP_Fair`）生效，可在控制台输入 `smap status` 验证。
   > 说明：客户端是否安装 SimpleMap 均为**可选（`Both_Optional`）**，未安装的玩家不受任何影响。

---

## 从源码编译与离线测试

需要 `.NET 8 SDK` 与本地 Unturned `Managed` 目录（或将依赖 DLL 放入 `libs/`）：

```powershell
# 编译 Release 模块 DLL
dotnet build SimpleMap.csproj -c Release

# 运行零 NuGet 离线测试套件（19 项核心逻辑断言）
dotnet run --project Tests/SimpleMap.Tests.csproj -c Release
```

---

## 更新日志

### v1.1.0
- **原生双端支持（`Both_Optional`）**：单 DLL 同步适配客户端与 U3DS 专用服，原版客户端零发包透明兼容。
- **服务端策略与无服务端静默**：新增 `server_config.json`（27 项配置 + 双语 Schema）、`PVP_Fair`/`PVE_Coop`/`Hardcore`/`Custom` 预设、`smap` 管理指令，以及无服务端时的 **Vanilla Safe Fallback** 自动静默。
- **联机功能完善**：服务端全图空投同步、公共地标 POI 管理、权威安全传送（冷却/战斗保护/防篡改）、路径点分服隔离存储，修复远距玩家 `CulledPosition` 幽灵点 Bug。
- **U3DS ABI 兼容修复**：修复专用服 `Dedicator.IsDedicatedServer` 常量裁剪导致的 `MissingMethodException`。
- **架构重构与离线测试**：拆解 `InformationMapEnhancer`（隔离 26 处反射、统一双视口覆盖层规划与池化渲染、收口单点传送权威），新增 19 项零依赖离线测试。

### v1.0.0
- 首个正式版发布：HUD 小地图、边界外战术网格、World Map 增强、双引擎纵深地图、空投追踪、路径点/死亡点、单人传送、无晃动 3D 标点及原生配置面板。

---

## 开源协议

本项目基于 [GNU General Public License v3.0](LICENSE) 开源。
