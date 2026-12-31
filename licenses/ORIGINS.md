# Soil Linux 0.1.0-alpha.1 来源记录

2026-12-31 · Linux 移植与维护 FreezeNovo。此版本独立维护，未获游戏厂商、goatcorp、ottercorp 或 AtmoOmen 官方背书。上游代码、图形和名称的权利仍归各自权利人。下列路径以源码包根目录为准。

## 项目与标识

| 内容 | 来源和使用方式 |
| --- | --- |
| 启动器 | [ottercorp/XIVLauncher.Core](https://github.com/ottercorp/XIVLauncher.Core/tree/722256b9546e4479c5965cf0d996ebda6e3c6b21)，[GPLv3](https://github.com/ottercorp/XIVLauncher.Core/blob/722256b9546e4479c5965cf0d996ebda6e3c6b21/LICENSE) |
| 共享库 | [ottercorp/FFXIVQuickLauncher](https://github.com/ottercorp/FFXIVQuickLauncher/tree/85f93d05516e02c6e98b2a1215f660c5f1a436b3)，原许可保存在 `lib/FFXIVQuickLauncher/LICENSE`，本版所需代码已直接收录 |
| 橙色程序图标 | [AtmoOmen/FFXIVQuickLauncher 的 Soil 说明](https://github.com/AtmoOmen/FFXIVQuickLauncher/blob/6dfbef973a197960456b47313113e24a147e0651/README.md)明确使用 [logo.png](https://github.com/AtmoOmen/FFXIVQuickLauncher/blob/6dfbef973a197960456b47313113e24a147e0651/src/XIVLauncher/Resources/logo.png)。该文件与同目录 [dalamud_icon.ico](https://github.com/AtmoOmen/FFXIVQuickLauncher/blob/6dfbef973a197960456b47313113e24a147e0651/src/XIVLauncher/Resources/dalamud_icon.ico) 均原样使用，依据为[该版本的 GPLv3](https://github.com/AtmoOmen/FFXIVQuickLauncher/blob/6dfbef973a197960456b47313113e24a147e0651/LICENSE)。程序包另附同一 PNG 供桌面快捷方式使用 |
| 上游界面 | 原蓝色图案可追溯至 [goatcorp 的 2020 年提交](https://github.com/goatcorp/FFXIVQuickLauncher/commit/13f0190d2d37a078d3eb4c1248b7f9b86a71ddc1)。保留 [2022 年背景](https://github.com/goatcorp/FFXIVQuickLauncher/commit/7d736e2b200c7aa39e20280cd29c92247108e680)与 ottercorp 的 [Steam Deck 中文引导](https://github.com/ottercorp/XIVLauncher.Core/commit/7d1a6d5904a9cc507103ad867de9e2b0a1b007d5)及[修订](https://github.com/ottercorp/XIVLauncher.Core/commit/de50af909c92a408b3e574f1086c777047604856)。着色器及对应源文件保留在 `src/XIVLauncher.Core/Shaders` |
| 字体 | 原版 Noto Sans CJK SC 与 Font Awesome 5 Free Solid，见 NOTICE.txt、upstream/Noto.txt 与 upstream/FontAwesome.txt。未修改字体或将字形拆成独立图标集 |

以上图形按所在 GPLv3 项目随软件分发。核对的版本中没有找到另列的图形许可例外，也未找到独立商标授权或完整的原始美术委托记录。本说明不授予将上游名称或图形用于独立品牌宣传的权利。

## 登录组件

`src/XIVLauncher.Core/Resources/binaries/sdologinentry64.dll` 是 [ottercorp 在 d93803b2 加入启动器构建的文件](https://github.com/ottercorp/FFXIVQuickLauncher/commit/d93803b21ac36fef282fbf0f5e59c7209b74c251)，采用[该提交的 GPLv3](https://github.com/ottercorp/FFXIVQuickLauncher/blob/d93803b21ac36fef282fbf0f5e59c7209b74c251/LICENSE)。用户客户端自带的同名游戏文件不随包提供。

- SHA-256 为 `a7ae15660d00eb0b15e76902736721d2cc7450fed811dfbde879a07336ae65cd`，与上游相同。版本资源显示 ottercorp、SdoLoginEntry64-ThirdParty、1.0.0.1。
- `licenses/sdologinentry64/` 保留[同一提交的工程](https://github.com/ottercorp/FFXIVQuickLauncher/tree/d93803b21ac36fef282fbf0f5e59c7209b74c251/src/sdologinentry64)、头文件、源文件、资源、筛选文件和许可。未附非构建输入的登录示例 ff.bat。六个工程文件也与[加入二进制前的源码版本](https://github.com/ottercorp/FFXIVQuickLauncher/commit/f5ccdce92c13ab2805dec3ad3617de12eec0bfba)逐字节一致。
- PE 时间戳为 2022-08-30 UTC，链接器版本 14.33。3 个导出名称、8 项版本资源与 7 个宽字符串均与工程一致。上述证据支持源码对应关系，未在 Windows 上用 MSVC 重建，未证实该 DLL 可逐字节复现。
- Windows SDK 10 和 Visual Studio 2022 C++ 工具链 v143 环境下，在工程目录执行 `msbuild sdologinentry64.vcxproj /p:Configuration=Release /p:Platform=x64 /p:OutDir=bin\\`。Linux 构建使用锁定的上游 DLL。修改组件后需重新核对摘要、相关保护与测试。

## 依赖与复核

[Downloader 2.2.8](https://www.nuget.org/packages/Downloader/2.2.8) 的包内许可为 GPLv3。[对应提交](https://github.com/bezzad/Downloader/tree/8a0a5e6f1e5b575e64b0b6d073754205ac222890)的 20 个库输入文件、README 和 LICENSE 已逐字节比对，位于 `third-party/Downloader`，不包含上游签名密钥。其余包版本、版权、许可路径和包摘要见 COMPONENTS.tsv。源码包内的 `licenses/ORIGINS.sha256` 用于核对上述关键输入，不代替发布者签名。
