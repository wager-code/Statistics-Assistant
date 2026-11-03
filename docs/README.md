# 文档导航

## 2026-11-04工程清理

已删除当前手动版不再使用的独立NotificationProbe（含Core）、WeChatUiProbe、HookResearchProbe、HookSdkAbiProbe、HookSdkConnectionProbe，以及对应6个实验测试/控制项目和18个实验脚本。解决方案已移除这些入口。安装包图标移到MessageAssistant.Setup/Assets，打包不再依赖通知探针。

保留当前号码/金额解析、会话、时间筛选、Excel、人工修正、SQLite与备份测试。Receiving、NativeCounterProbe等仍有被引用的共用/历史兼容代码，不可当作无引用垃圾强删；正常手动启动仍不连接微信。玩法知识库、未来计划和历史数据保留。已删源码可从GitHub提交430e12737d180415573bae87a9d082a85633aff4恢复，不在本机复制一份完整源码占空间。

日常只维护一个免安装客户端；过期安装器/MSIX可清理，交付索引使用scripts/Prepare-Delivery.ps1 -ClientOnly，不强制为小改动重建安装包。scripts/Clean-Workspace.ps1默认仅预演，-Apply清理闲置旧产物与已归属bin缓存；检查运行占用、路径与链接，遇到数据库/表格/备份等用户数据跳过。保留packages和obj增量缓存，避免下次反复下载/全量构建。历史版本资料如下，不表示已删除的实验项目仍可运行。


## 当前入口

- [项目说明](../README.md)：功能、环境、数据路径与运行边界。
- [开发交接](HANDOFF.md)：模块责任、构建、测试和协作方式。
- [当前状态与路线图](ROADMAP.md)：已有能力、待验证事项、未来候选功能与规则冲突。
- [架构](ARCHITECTURE.md)：层次、端口和生命周期。
- [集中验收](USER-ACCEPTANCE-V0.10.md)：用户操作步骤。
- [交付与剩余边界](RELEASE-READINESS.md)：本轮代码、跳过的实测与不能由自动测试代替的项目。
- [界面对照](../design-qa.md)：原生运行截图的本机证据和剩余差异。

## 玩法知识与未来需求

- [玩法知识库](lottery-knowledge/README.md)
- [规则](lottery-knowledge/rules.md)、[教学示例](lottery-knowledge/examples.md)、[2026生肖表](lottery-knowledge/zodiac-2026.md)
- [原35项功能对照](lottery-knowledge/feature-comparison.md)：保留历史基线和需求；最新实现进展对照 ROADMAP。

## 实测与历史研究

- [群名与账号观察](GROUP-NAMES-LIVE-2026-10-29.md)、[持续群接收](CONTINUOUS-RECEIVE-LIVE-2026-10-29.md)
- [Windows通知接口可行性](FEASIBILITY.md)、[UI只读验证](WECHAT-UI-PROBE.md)
- 其他带版本、日期的报告保留为历史过程记录，不自动代表当前版本状态。判断现状先看项目README、ROADMAP和对应版本的测试证据。

文档不保存真实消息、客户身份、数据库、备份或本机安装路径。编译产物和完整测试报告保存在本机忽略目录，不能把需求文档当作运行成功证明。
