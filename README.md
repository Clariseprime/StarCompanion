<div align="center">

<img src="Resources/FleetManagerIcon-v2.png" width="104" alt="星伴">

# 星伴 · Star Companion

**给《星际公民》飞行员的本地舰队手册**

从挑选下一艘船，到记录最后一次着陆。

![Windows](https://img.shields.io/badge/Windows-x64-6354A2?style=flat-square) ![WPF](https://img.shields.io/badge/.NET_10-WPF-7756BB?style=flat-square) ![Version](https://img.shields.io/badge/版本-4.4.0-217665?style=flat-square)

[下载开发版](https://github.com/Clariseprime/StarCompanion/releases/download/v4.4.0/StarCompanion-4.4.0-Development-win-x64.zip)　·　[内测版更新](https://github.com/Clariseprime/StarCompanion/releases/download/v4.4.0/StarCompanion-4.4.0-Delta.exe)　·　[版本记录](CHANGELOG.md)

</div>

---

### 一次航行，从选船开始

| 出发前 | 途中 | 返航后 |
| --- | --- | --- |
| 并排对比两到三艘舰船，查看尺寸、定位与制造商 | 查找常用地点，查看舰队状态与提醒 | 写下飞行日志，整理图片，备份本地记录 |

在首页和概览查看舰队近况。通知中心集中管理提醒，设置里可以切换主题。等朋友上线时，还可以玩一局扫雷或小恐龙跳一跳。

### 选择适合你的版本

| | 开发版 · 明文 | 内测版 · 加密 |
| --- | --- | --- |
| 第一次使用 | 下载 Development ZIP，完整解压，运行 **星伴.exe** | 需要已有的授权安装包及有效授权，仓库不提供初装包 |
| 升级 | 解压到独立程序目录 | 已安装 4.2 或 4.3 时，备份后退出星伴，运行 **4.4 Delta**，已累积 4.3 内容 |
| 默认数据目录 | `%LOCALAPPDATA%\StarCompanion\Development\Data` | `%LOCALAPPDATA%\StarCompanion\Beta\Data` |
| 数据保护 | 本地明文，方便调试 | AES-GCM 加密，Windows DPAPI 保护密钥 |

> 两个版本默认分开保存。自选目录以软件设置为准，请勿共用同一数据目录。开发版会沿用本机已有的开发数据，解压新副本不会创建独立档案。请勿把差异包应用到开发版。

### 从源码运行

在 Windows x64 安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在项目根目录执行

```powershell
dotnet run --project StarCitizenFleetManager.csproj -c Debug
```

| 目录 | 用途 |
| --- | --- |
| [Views](Views) · [ViewModels](ViewModels) | WPF 界面、页面状态和交互 |
| [Models](Models) · [Services](Services) | 舰队、飞行日志、提醒、本地存储与授权 |
| [Data](Data) · [Resources](Resources) | 舰船与地点目录、主题、字体和图标 |
| [Games](Games) | 小游戏组件 |

开发版与内测版共用业务源码。受保护的发行构建还需要独立配置授权、混淆、完整性签名及安装载荷。仓库不提供发行凭证、私钥或用户存档。

### 反馈与致谢

[提交问题](https://github.com/Clariseprime/StarCompanion/issues) 时请附版本、操作步骤与预期表现。截图请遮住授权码、设备标识、个人目录与账号信息。

星伴是独立制作的非官方工具，与 Cloud Imperium Games 无隶属关系。游戏名称、商标及相关素材归各自权利人所有。第三方声明见 [Notices](Resources/Notices) 与 [字体说明](Resources/Fonts)。
