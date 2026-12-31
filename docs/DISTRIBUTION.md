# 免费分发源码和预编译包

0.1.0-alpha.1，修改日期 2026-12-31。本页记录分发准备和证据范围，不构成法律意见。

## 同版交付

1. 在干净工作树运行 `./scripts/build.sh --test` 和 `./scripts/export-source.sh`。从源码归档重新构建并核对预编译包。源码归档内应有共享库、构建脚本、版本清单、资源、登录组件工程及 Downloader 库源码。
2. 在同一下载页以相同访问条件免费提供两个压缩包和校验清单。预编译包仍可下载期间保留对应源码。每一版都按 BUILD 与 SOURCE-REVISIONS 配对，不用滚动分支替代。源码直接收录共享库。请优先提供本项目导出的带版本记录的源码归档。
3. 保留原版权、许可、无担保声明和修改日期，向接收者保留 GPL 赋予的使用、修改与再分发权利。免费是本项目的分发选择，不应另加禁止商业使用或禁止转发的条件。依据为 [GPLv3 第 4 至 6 节](https://spdx.org/licenses/GPL-3.0-only.html)，本项目采用第 6(d) 节的在线分发方式。
4. 发布前检查 [随包声明](../licenses/NOTICE.txt) 和 [运行时清单](../licenses/COMPONENTS.tsv)。清单由实际发布目标及还原缓存生成。变更 SDK 或依赖后重新比对，特别注意附带的原生库、字体、图像及新增许可。清单记录包哈希以便复核，不提供发布者签名。

## 重点组件

- **登录组件与标识**。来源、授权依据、工程构建方法和核查边界见[来源记录](../licenses/ORIGINS.md)。仅随包提供上游启动器组件。禁止混入用户客户端里的游戏原件、备份、账号或测试目录。
- **Downloader 2.2.8**。[NuGet 包](https://www.nuget.org/packages/Downloader/2.2.8) 内的 LICENSE 为 GPLv3。按其元数据引用的[提交](https://github.com/bezzad/Downloader/tree/8a0a5e6f1e5b575e64b0b6d073754205ac222890)附库代码、项目、资源、说明和许可证。未附上游签名密钥、演示或测试。启动器正常构建使用 NuGet 包。单独验证未签名库可运行下方命令。
- **字体和依赖**。两款字体按 [SIL OFL 1.1](https://openfontlicense.org/open-font-license-official-text/) 保留版权和条款，未修改字体。保留 .NET、SQLite、ImGui 及其他组件随附许可和第三方声明。Linux 构建不使用 ImageSharp、Steam SDK 或 Windows 启动库。发布仓库采用独立的源码快照，未引入旧平台二进制的提交历史。
- **外部服务**。游戏和插件的使用许可、服务条款及商标授权分别判断。未附框架、Wine、DXVK、游戏文件或插件。运行时下载不代表允许再打包。如将来改为捆绑或自建镜像，需重新核查对应版本。

```sh
dotnet build third-party/Downloader/src/Downloader/Downloader.csproj -c Release -p:TargetFrameworks=netstandard2.0 -p:GeneratePackageOnBuild=false -p:SignAssembly=false
```
