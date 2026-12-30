<div align="center">

<img src="Resources/FleetManagerIcon-v2.png" width="110" alt="星伴 Star Companion" />

# 星伴 · Star Companion

**给《星际公民》飞行员的本地舰队手册**

从挑选下一艘船，到记录最后一次着陆。

[![Release](https://img.shields.io/badge/Release-v4.4.0-3a3f4a?style=flat-square)](https://github.com/Clariseprime/StarCompanion/releases/tag/v4.4.0)
[![Platform](https://img.shields.io/badge/Windows-x64-3a3f4a?style=flat-square)](https://github.com/Clariseprime/StarCompanion/releases)
[![.NET](https://img.shields.io/badge/.NET_10-WPF-e07b39?style=flat-square)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-e07b39?style=flat-square)](LICENSE)

[⬇ 下载开发版](https://github.com/Clariseprime/StarCompanion/releases/download/v4.4.0/StarCompanion-4.4.0-Development-win-x64.zip) · [内测版更新](https://github.com/Clariseprime/StarCompanion/releases/download/v4.4.0/StarCompanion-4.4.0-Delta.exe) · [版本记录](CHANGELOG.md) · [English](#english)

</div>

---

## 功能

| 模块 | 说明 |
| --- | --- |
| 🚀 **舰队管理** | 舰船列表与卡片网格，当前舰船置顶，四档状态分级（就绪 / 待命 / 维护 / 停用），舰队状态一览 |
| ⚖️ **舰船对比** | 并排对比两到三艘舰船的尺寸、定位与制造商，普通滚轮纵向滚动、Shift + 滚轮横向浏览表格 |
| 📍 **地点收藏** | 内置地点目录，快速查找常用地点并收藏管理 |
| 📓 **飞行日志** | 记录每次航行，整理图片，查看航行轨迹图 |
| 💾 **本地备份** | 数据保存在本机，支持导出 / 恢复；内测版提供口令加密备份（AES-GCM，密钥由 Windows DPAPI 保护） |
| 🔔 **通知中心** | 提醒集中管理，托盘常驻 |
| 🎮 **小游戏** | 等朋友上线时，可以玩一局扫雷或小恐龙跳一跳 |

## 一次航行，从选船开始

| 出发前 | 途中 | 返航后 |
| --- | --- | --- |
| 并排对比舰船，查看尺寸、定位与制造商 | 查找常用地点，查看舰队状态与提醒 | 写下飞行日志，整理图片，备份本地记录 |

## 截图

> 暂未提供界面截图。后续截图将统一放在 `docs/screenshots/` 目录下（主界面 / 舰船对比 / 飞行日志），在此之前不以其他图片代替界面展示。程序图标与舰体参考图见 [Resources](Resources)。

## 下载与安装

前往 [Releases](https://github.com/Clariseprime/StarCompanion/releases) 下载最新版 **v4.4.0**，并按需核对 `SHA256SUMS.txt`。

### 选择适合你的版本

| | 开发版 · 明文 | 内测版 · 加密 |
| --- | --- | --- |
| 第一次使用 | 下载 Development ZIP，完整解压，运行 **星伴.exe** | 需要已有的授权安装包及有效授权，仓库不提供初装包 |
| 升级 | 解压到独立程序目录 | 已安装 4.2 或 4.3 时，备份后退出星伴，运行 **4.4 Delta**（已累积 4.3 内容） |
| 默认数据目录 | `%LOCALAPPDATA%\StarCompanion\Development\Data` | `%LOCALAPPDATA%\StarCompanion\Beta\Data` |
| 数据保护 | 本地明文，方便调试 | AES-GCM 加密，Windows DPAPI 保护密钥 |

> 两个版本默认分开保存数据。自选目录以软件设置为准，请勿共用同一数据目录，也请勿把差异包应用到开发版。

## 技术栈

- **界面**：WPF（.NET 10，`net10.0-windows`），自包含发布，Windows x64
- **图形**：SkiaSharp
- **授权**：Cryptolens.Licensing（仅内测版发行流程使用）
- **数据**：本地 JSON 目录（舰船 / 地点）+ 本地用户数据存储

## 项目结构

| 目录 | 用途 |
| --- | --- |
| [Views](Views) · [ViewModels](ViewModels) | WPF 界面、页面状态和交互 |
| [Models](Models) · [Services](Services) | 舰队、飞行日志、提醒、本地存储与授权 |
| [Data](Data) · [Resources](Resources) | 舰船与地点目录、主题、字体和图标 |
| [Games](Games) | 小游戏组件（扫雷、小恐龙） |

## 开发指南

在 Windows x64 安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在项目根目录执行：

```powershell
dotnet run --project StarCitizenFleetManager.csproj -c Debug
```

开发版与内测版共用业务源码。受保护的发行构建还需要独立配置授权、混淆、完整性签名及安装载荷；仓库不提供发行凭证、私钥或用户存档。

## 已知限制

- 仅支持 Windows 10 / 11 x64，无 macOS / Linux 版本。
- 内测版初装包不在仓库提供，仅通过差异包为已授权用户升级。
- 舰船与地点数据为内置目录快照，不与游戏实时数据同步。
- 开发版滚轮横向浏览修复晚于内测差异包打包时间，未包含在 4.4.0 内测更新中。

## 反馈

[提交 Issue](https://github.com/Clariseprime/StarCompanion/issues) 时请附版本、操作步骤与预期表现。截图请遮住授权码、设备标识、个人目录与账号信息。

## 许可证与声明

自有代码采用 [MIT 许可证](LICENSE)。字体、品牌标识与第三方组件遵循各自许可，见 [Resources/Notices](Resources/Notices) 与 [字体说明](Resources/Fonts)。

星伴是独立制作的非官方工具，与 Cloud Imperium Games 无隶属关系。《星际公民》、游戏名称、商标及相关素材归各自权利人所有。

<div align="center">

*从挑选下一艘船，到记录最后一次着陆。* ✨

</div>

---

<a id="english"></a>

<div align="center">

<img src="Resources/FleetManagerIcon-v2.png" width="110" alt="Star Companion" />

# Star Companion · 星伴

**A local fleet handbook for Star Citizen pilots**

From choosing your next ship to logging your final landing.

[![Release](https://img.shields.io/badge/Release-v4.4.0-3a3f4a?style=flat-square)](https://github.com/Clariseprime/StarCompanion/releases/tag/v4.4.0)
[![Platform](https://img.shields.io/badge/Windows-x64-3a3f4a?style=flat-square)](https://github.com/Clariseprime/StarCompanion/releases)
[![.NET](https://img.shields.io/badge/.NET_10-WPF-e07b39?style=flat-square)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-e07b39?style=flat-square)](LICENSE)

[⬇ Download the Development build](https://github.com/Clariseprime/StarCompanion/releases/download/v4.4.0/StarCompanion-4.4.0-Development-win-x64.zip) · [Beta delta update](https://github.com/Clariseprime/StarCompanion/releases/download/v4.4.0/StarCompanion-4.4.0-Delta.exe) · [Changelog](CHANGELOG.md) · [中文](#星伴--star-companion)

</div>

---

## Features

| Module | Description |
| --- | --- |
| 🚀 **Fleet management** | Ship list and card grid, current ship pinned, four discrete status levels (ready / standby / maintenance / inactive), fleet status overview |
| ⚖️ **Ship comparison** | Compare two to three ships side by side — size, role and manufacturer; scroll vertically with the wheel, horizontally with Shift + wheel |
| 📍 **Location bookmarks** | Built-in location catalog for quickly finding and saving the places you visit |
| 📓 **Flight journal** | Log every flight, organize pictures and review your flight graph |
| 💾 **Local backup** | Data stays on your machine, with export / restore; the Beta build adds passphrase-encrypted backups (AES-GCM, keys protected by Windows DPAPI) |
| 🔔 **Notification inbox** | Centralized reminders, system-tray resident |
| 🎮 **Mini games** | A round of Minesweeper or Dino Jump while you wait for friends |

## Every flight starts with choosing a ship

| Before departure | En route | After landing |
| --- | --- | --- |
| Compare ships side by side: size, role, manufacturer | Look up locations, check fleet status and reminders | Write the flight journal, organize pictures, back up your records |

## Screenshots

> No UI screenshots are provided yet. Screenshots will live in `docs/screenshots/` (main window / ship comparison / flight journal); until then, no other artwork stands in for the actual interface. The app icon and hull reference art are in [Resources](Resources).

## Download & install

Get the latest release **v4.4.0** from [Releases](https://github.com/Clariseprime/StarCompanion/releases) and verify against `SHA256SUMS.txt` if you wish.

### Pick your edition

| | Development · plaintext | Beta · encrypted |
| --- | --- | --- |
| First use | Download the Development ZIP, extract it fully, run **星伴.exe** | Requires an existing licensed installer and a valid license; no initial installer is provided in this repository |
| Upgrading | Extract to a separate program folder | On 4.2 or 4.3: back up, exit Star Companion, run the **4.4 Delta** (includes the 4.3 update) |
| Default data folder | `%LOCALAPPDATA%\StarCompanion\Development\Data` | `%LOCALAPPDATA%\StarCompanion\Beta\Data` |
| Data protection | Plaintext locally, convenient for debugging | AES-GCM encryption, keys protected by Windows DPAPI |

> The two editions store data separately by default. Follow the in-app setting if you choose a custom folder; never share one data folder between editions, and never apply the delta package to the Development build.

## Tech stack

- **UI**: WPF on .NET 10 (`net10.0-windows`), self-contained publishing, Windows x64
- **Graphics**: SkiaSharp
- **Licensing**: Cryptolens.Licensing (Beta release flow only)
- **Data**: local JSON catalogs (ships / locations) + local user data storage

## Project structure

| Folder | Purpose |
| --- | --- |
| [Views](Views) · [ViewModels](ViewModels) | WPF UI, page state and interaction |
| [Models](Models) · [Services](Services) | Fleet, flight journal, reminders, local storage and licensing |
| [Data](Data) · [Resources](Resources) | Ship & location catalogs, themes, fonts and icons |
| [Games](Games) | Mini games (Minesweeper, Dino Jump) |

## Development

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows x64, then run from the repository root:

```powershell
dotnet run --project StarCitizenFleetManager.csproj -c Debug
```

Both editions share the same business source. Protected release builds additionally require separate licensing configuration, obfuscation, integrity signing and installer payloads; this repository contains no release credentials, private keys or user saves.

## Known limitations

- Windows 10 / 11 x64 only; no macOS / Linux build.
- The Beta initial installer is not distributed here; licensed users upgrade via delta packages only.
- Ship and location data are built-in catalog snapshots and do not sync with live game data.
- The Development build's Shift + wheel fix landed after the 4.4.0 Beta delta was packaged and is not included in that delta.

## Feedback

Please [open an Issue](https://github.com/Clariseprime/StarCompanion/issues) with the version, steps to reproduce and expected behavior. Redact license keys, device identifiers, personal folders and account information from screenshots.

## License & disclaimer

Original code is released under the [MIT License](LICENSE). Fonts, brand logos and third-party components remain under their own licenses — see [Resources/Notices](Resources/Notices) and the [font notes](Resources/Fonts).

Star Companion is an unofficial, independently developed tool and is not affiliated with Cloud Imperium Games. Star Citizen, game names, trademarks and related assets belong to their respective owners.

<div align="center">

*From choosing your next ship to logging your final landing.* ✨

</div>
