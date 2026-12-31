# Soil Linux

**Soil Linux** 是 [XIVLauncherCN (Soil)](https://github.com/AtmoOmen/FFXIVQuickLauncher) 的非官方 Linux 移植项目，旨在为 Linux 用户提供与 Soil 一致的国服启动及插件生态体验。

本项目基于 goatcorp 和 ottercorp 的 XIVLauncher.Core 及 FFXIVQuickLauncher 开发，接入 AtmoOmen 维护的 Soil 框架与插件分发体系。

**v0.1.0-alpha.1 · Linux x86_64**

为使用盛趣国服现有客户端的玩家提供扫码登录、可选快速登录、Wine 环境准备和可选的 Soil / Dalamud 加载。开发和实测环境为 CachyOS x86_64。首次使用请先备份游戏客户端和角色配置。暂不支持从零安装、游戏修复或 WeGame 登录。

**隐私提醒**　启用 Dalamud 时，Soil 默认向 Universalis 上传市场数据，可能包含上传者标识、世界和交易相关名称。可在 Dalamud 设置 → 常规关闭“匿名上传市场数据”。若希望首次使用时也不提交数据，请先禁用 Dalamud。[详细说明](docs/USAGE.md#联网和隐私)

## 下载与使用

请在同一发行页下载 Linux x64 预编译包、对应源码包和 SHA256SUMS，放在同一目录。先检查下载，再解压到新的目录。

```sh
sha256sum -c SHA256SUMS
tar -xzf Soil-Linux-v0.1.0-alpha.1-linux-x64.tar.gz
cd Soil-Linux-v0.1.0-alpha.1-linux-x64
sha256sum -c --quiet SHA256SUMS
./start-soil.sh --check-data-dir
```

阅读[使用与恢复说明](docs/USAGE.md)，准备好独立游戏副本后运行 `./start-soil.sh`。选择包含 `boot` 和 `game` 的根目录。补丁和登录会写入客户端，登录组件会保留同目录的原件备份。默认数据目录为 `~/.local/share/soil-linux`。使用第三方工具可能带来账号风险。

## 从源码构建

使用完整源码包或克隆本仓库。共享库源码已直接收录在 `lib/FFXIVQuickLauncher`，无需拉取子模块。准备 Bash、GNU coreutils、diffutils、tar、gzip、Git、Python 3.11 以上和 .NET 10 SDK。验证所用 SDK 为 10.0.401。初次还原 NuGet 包需要联网。SDK 不在 PATH 时可通过 `SOIL_DOTNET` 指定 dotnet 的绝对路径。

```sh
./scripts/build.sh --test
./dist/current/start-soil.sh --check-data-dir
```

仅构建时可省略 `--test`。自包含预编译包不需要额外安装 Linux .NET SDK。每次输出到独立的 `dist/build.*/`，构建成功后 `dist/current` 指向本次结果。登录组件与附带库的单独重建方法见[分发说明](docs/DISTRIBUTION.md)。

## 实测与维护

- 在独立客户端副本上验证了扫码、自动登录、设置保存、无框架启动、框架更新和 DailyRoutines 部分功能。详情与限制见[发行说明](RELEASE.md)。游戏补丁实际写入没有在本轮实测。
- `--test` 执行离线功能与发行检查、维护工具编译以及入口测试。测试不启动游戏。上游更新可能影响后续兼容性。
- [自动维护说明](docs/MAINTENANCE.md) · [上游巡检](https://github.com/FreezeNovo/Soil.Linux/actions/workflows/upstream-monitor.yml) · [构建与回归](https://github.com/FreezeNovo/Soil.Linux/actions/workflows/build-test.yml)
- `python3 scripts/check-upstreams.py` 只读查询公开元数据。退出码 0 表示一致，1 表示有变化，2 表示检查未完成。不会改依赖或推送代码。
- `./scripts/export-source.sh` 从干净的 Git 仓库导出源码，包含版本记录和构建输入。源码包的 SOURCE-REVISIONS 与预编译包的 BUILD 对应。

## 致谢

感谢 goaaats、Bluefissure、goatcorp、ottercorp、AtmoOmen 及所有上游贡献者。基于 [XIVLauncher.Core](https://github.com/ottercorp/XIVLauncher.Core) 和 [FFXIVQuickLauncher](https://github.com/ottercorp/FFXIVQuickLauncher)，参照 [Soil](https://github.com/AtmoOmen/FFXIVQuickLauncher)。

## 免责声明

- 本项目为非官方启动器，亦非[Soil](https://github.com/AtmoOmen/FFXIVQuickLauncher)的官方Linux移植，与 `SQUARE ENIX`、`盛趣游戏` 均无附属关系。
- 使用任何第三方启动器都可能伴随潜在风险，请自行评估并承担后果。
- 项目以社区维护为主，不承诺对所有环境、所有外部服务异常都提供即时支持。

项目沿用 [GNU GPL v3](LICENSE)，无担保。其他组件按各自许可证提供。详见[随包声明](licenses/NOTICE.txt)、[来源记录](licenses/ORIGINS.md)与[运行时组件表](licenses/COMPONENTS.tsv)。
