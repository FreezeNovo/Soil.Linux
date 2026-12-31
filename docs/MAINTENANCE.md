# Soil Linux 自动维护

[上游巡检](https://github.com/FreezeNovo/Soil.Linux/actions/workflows/upstream-monitor.yml) 和 [Linux 构建与回归](https://github.com/FreezeNovo/Soil.Linux/actions/workflows/build-test.yml) 都在 GitHub 托管的 Ubuntu x64 环境中运行。无需保持个人电脑在线，也无需提供个人令牌、游戏目录、账号或插件配置。

## 从哪里看结果

查看 [机器人汇总 Issue](https://github.com/FreezeNovo/Soil.Linux/issues?q=is%3Aissue+author%3Aapp%2Fgithub-actions+in%3Atitle+%E4%B8%8A%E6%B8%B8%E5%85%BC%E5%AE%B9%E6%80%A7%E7%8A%B6%E6%80%81)。关注这条 Issue 可收到新告警评论。上方日期是最近一次完整验证的 UTC 日期。每次巡检的时间、摘要和日志保留在 Actions 中。需要立即复测时，在“上游巡检”页面点 Run workflow，选择 main。

- 普通更新仅刷新表格。内容不变时不写入。机器人使用正文中的隐藏标记识别同一条 Issue 并保存验证记录，请把人工记录写在评论区。关闭该 Issue 后下次巡检会重新打开。
- 国服强制版本、框架版本、插件最高 API、同版本文件摘要发生变化时优先复核。Soil 及直接引用的国服源码若涉及登录或游戏启动，也列入优先复核。路径匹配只用于初筛，点差异链接查看具体改动。
- 单次元数据检查异常标为待重试。同一来源连续两次未完成会告警并标红。完整验证失败立即标红，下次再次验证。新的优先复核项会在已有 Issue 下评论，持续相同的告警不重复评论。若工作流本身中断，请看 Actions 日志。
- 先判断是否需要重新运行。确认上游接口或依赖变化后，再手工适配、复核分发许可、更新对照值。游戏登录、补丁写入、框架加载、插件功能和退出保存仍需在独立环境实测。

## 覆盖范围

| 监控对象 | 检查方式 |
| --- | --- |
| ottercorp 的 Core / cn、QuickLauncher / xlcore 和 CN，AtmoOmen / CN，goatcorp 的 Core 和 QuickLauncher，LingLambda | 对照分支提交，链接差异并按路径初筛 |
| Dalamud 稳定版、DalamudAssets 源码、R2 清单 | 检查发布资产、文件清单和摘要，跳过预发布版 |
| .NET 10.0 | 核对 Windows x64 基础和桌面运行库的配套版本与 SHA-512，跨系列升级需要人工复核 |
| SDO-V3、PluginDistD17 | 读取国服强制版本、插件索引结构与摘要、数量及最高 API，跳过插件包下载 |
| wine-xiv-git、xlcore-distrib | 观察 Arch 构建发布与分发仓库提交，Wine 和 DXVK 的选版、替换和游戏实测由维护者处理 |

[对照值](../scripts/upstream-baseline.json) 保留首版已有记录，新增来源按首次接入时的公开元数据登记，Wine 对照项目选用的版本。它们用于提示差异，不会自动写回仓库或改变客户端的版本选择。可在本地用 `python3 scripts/check-upstreams.py` 查询，退出码 0、1、2 分别表示一致、有变化、未完成。

## 触发与权限

- 巡检计划为 UTC 每 3 小时的第 17 分钟，受 GitHub 调度影响可能延迟。公开仓库连续 60 天没有活动时，GitHub 可自动停用定时工作流，可在 Actions 中重新启用。参见 [GitHub 定时任务说明](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#schedule)。
- 首次检查、手动触发、main 提交或框架、资源、运行库快照变化，以及距上次验证满 7 天时，在三项分发信息齐全的前提下执行完整构建与验证。使用启动器的更新逻辑在临时目录安装两次，核对文件、版本与缓存。定时任务只在原仓库 main 生效。
- 向 main 推送或向其提交 PR 会运行构建、离线回归、许可清单与打包检查。构建任务仅有仓库读取权限。巡检另可读取 Issue，只有更新汇总的独立任务可写 Issue。使用自动生成的短期 GitHub 令牌，无需配置 Secrets。
- 工作流不合并上游代码、不升级固定依赖、不创建版本标签或发布包。关闭自动巡检可在对应 Actions 页面选择 Disable workflow。
