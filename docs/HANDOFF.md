# 当前交接：同页会话工作台（2026-11-03）

正常界面只保留统计总览、消息记录、设置。MainWindow.ManualDashboard在Root加载后将现有输入控件和预览控件移入总览工作台，底部固定粘贴区、右侧会话列表及本次核对。不重复实现识别/入账。

ManualSession元数据保存在Settings，空会话和选择可恢复。新记录保存ManualSessionId，名称只作原登记名快照；重命名只改元数据，不重写历史。旧无ID记录通过LegacyGroup原名归入会话，之后新增记录通过ID归入；Session作用域的SQL和Core过滤一致，重命名、金额、审计和导出不串会话。

恢复备份后刷新会话列表和选择。新建/重命名对名称和期待旧名称校验；旧草稿在会话变化后失效。旧解析/微信诊断仍为独立兼容范围，不被此UI变化启用。

此前交接保留如下：

# 2026-11-03 当前交接：按群手动粘贴

用户撤销日常微信识别需求，正常入口纯手动，不运行StartAccountRouting或DesktopAlerts初始化。新增PastedBetParser保留旧解析器历史兼容；MessageService.Paste拥有预览、规则核对、幂等批次提交，MainWindow.Paste负责逐群UI。

新原文及识别保存在独立manual-entry工作目录，RuleVersion=2026-11-03-manual。群名精确过滤贯通SQL和号码板，避免A群混入A群2。确认是保存该批并接受明确金额，不把自动结果伪标为人工复核。未知行保存但不累计。

现行规则与表达变体来自GitHub知识重置版，不恢复旧默认平码。暂未确认的中文/小数输入、连肖组合金额、撤单不猜测；生肖总额只支持选表后单生肖、精确平摊。普通群名相同必须使用不同本地名称；尚未设计跨粘贴自动识别微信聊天头或消息稳定ID。

下文保留历史交接记录：

# 开发交接指南

更新日期：2026-11-02。项目为 Windows 原生 C# / WinUI 3 桌面应用，当前开发版本 0.10.1；尚未发布正式 V1。此文档是当前工程入口，历史实验记录和玩法知识库继续保留。

## 接手顺序

1. 阅读根目录 [README](../README.md)、[AGENTS.md](../AGENTS.md)，了解运行边界和数据保护约束。
2. 阅读 [当前状态与路线图](ROADMAP.md)，区分代码已有、受控实测、待验证和候选需求。
3. 阅读 [架构](ARCHITECTURE.md)、[玩法知识库](lottery-knowledge/README.md)，再查看对应源码与自动测试。知识库示例不是实现证明。
4. 在独立合成数据目录构建和验证。不要用真实账号数据库做测试，不要修改正在被微信加载的 DLL。

## 目录与责任

| 目录/入口 | 职责 |
|---|---|
| `src/MessageAssistant` | WinUI 页面、公共样式、显示状态、系统适配；主界面通过 MainWindow 的分部文件拆分 |
| `src/MessageAssistant.Core` | 统一消息模型、ParserConfiguration、MessageClassification、号码金额解析、规则、时间与统计政策 |
| `src/MessageAssistant.Storage` | SQLite、账号归属、事务去重、人工复核历史、导入导出、备份恢复 |
| `src/MessageAssistant.Receiving` | 微信选择、账号生命周期、群接收白名单、目录暂存与完成后提交；不引用 WinUI 或 SQLite |
| `src/Native*` | 精确客户端适配、原生宿主、入口恢复；必须与生成的指纹清单配套构建 |
| `tests` | 分模块合成检查；界面内自检另外调用同一业务入口并使用隔离数据 |
| `scripts/Build-FromSource.ps1` | 完整原生构建、检查、指纹生成与主程序发布入口 |
| `scripts/Verify-V09.ps1` | 托管与原生 WinUI 合成流程；脚本名为历史命名，不代表当前产品版本 |
| `scripts/Build-Storage.ps1` | 固定输出角色、覆盖前占用核查与归属明确的缓存清理 |

修改 UI 优先看 `MainWindow.xaml`、`MainWindow.Layout.cs`、各 Workspace 与 `MainWindow.*.cs`。修改识别优先看 Core 的解析器及 `tests/MessageAssistant.Tests`。修改接收先看 `WeChatClientSelection`、`AccountSessionCoordinator`、`GroupReceptionController` 和 `GroupDirectoryCoordinator`，不要把进程操作塞入页面控件。

## 当前重要约定

2026-11-02用户新确认：未写玩法的有效数字金额默认平码，旧未注明记录只通过MessageClassification.Play投影归类，不批量改库。筛选、详情、金额导出共用投影，明确玩法与尾组不变；固定快照不追溯改写。本轮消息页改为14 DIP正文/筛选、26 DIP页标题、固定表头及独立原生滚动条；虚拟行需要在DataContext切换时更新行高。账号卡片显示序号仅提示窗口，技术PID折叠且精确选择仍绑定WeChatProcess(PID,Started)，不得拿友好名称替代账号证明。

HeaderMessageParser只处理正文前独立的明确特码/平码标题；使用NumberAmountParser的单片段入口和完整路径检查，避免把号码清单的逗号盲目切成消息。结构化金额解释不唯一、任一片段失败或资源限制超限时整条待处理。不扩展群默认或跨消息继承，不合并/丢弃重复追加；重复项仍受NumberBoardPolicy人工确认门控。知识库85元教学样例已成为源码回归用例，五份原知识文档保持原样。

- 数据只在本机 SQLite 保存。不同账号拥有独立工作区；schema4 的归属标记和跨账号备份拒绝不可移除；旧未绑定 schema3 不自动认领。
- 真实文字按会话稳定 ID 和消息 ID 去重；同文不同 ID 保留。总览、日期范围、导出与范围删除共用同一快照政策。
- 未写彩种的有效号码金额默认澳门；新奥/新澳/新澳门归新澳门。群和联系人不绑定固定彩种，不继承上一条消息。
- 旧无彩种数字记录由分类投影归澳门，不改写原始结果与人工历史。人工明确待确认的结果继续待确认。
- 当前无前缀的“未注明玩法”不推断为平码；门/新澳的已确认默认平码及门特/新澳特特码已接入。生肖“各数X/各X一个数”在手选表后按号码展开；生肖整项、组合与期号模型仍按路线图继续开发。
- 多开时选择一个微信。账号证明、目录与接收使用同一选择器；切换代次立即拒收旧回调，停止完成后才打开新账号库。进程提示不是账号凭据。
- 微信已连接与正在监控分开显示。零监控群也应显示账号已连接；账号失效不能凭旧 PID 显示已连接。
- 私聊只有配置/协议/存储基础，生产接收门控仍关闭。没有完整好友自动枚举，不采集好友昵称来填充账号选择列表。

## 构建与验证

环境：Windows x64、`global.json` 指定的 .NET SDK、VS2022 C++ 工具链、Windows SDK。当前原生脚本含 VS Enterprise 路径，新电脑需核对实际安装路径，环境不满足必须报告失败。

```powershell
pwsh -NoProfile -File scripts/Inspect-Environment.ps1
pwsh -NoProfile -File scripts/Build-FromSource.ps1 -RunManagedTests
pwsh -NoProfile -File scripts/Verify-V09.ps1 -ApplicationDirectory '<本次Client输出>' -IncludeAudit -IncludeAccounts
```

首次接手应做完整构建，以当前原生源代码重新生成配套指纹；不得把本机生成清单与另一份旧 DLL 混用。上传快照把旧单群实验默认 ID 去标识化为 `10000000000@chatroom`，它是合成占位，不是可用微信群。此处理不改变按用户所选白名单接收的生产路径。旧诊断实验的真实目标需要在授权范围内另行配置，不能靠共享的默认值读取任何群。

默认输出复用 `artifacts` 的固定角色；本机 `local-only/build-locations.json` 可映射到既有目录，但不提交。不要为每轮修复克隆源码、生成新版本文件夹或完整便携包。离线依赖在 `packages`，不提交 Git；实际运行不要求用户安装开发 SDK。

## 如何解读测试结果

已有受控实测覆盖单客户端群名、稳定消息 ID、免打扰、关闭后停收、助手重开、历史回看与账号往返隔离；样本有限，不承诺全量长期送达。多微信选择与零群连接状态修复有合成 UI/生命周期检查；多开长期稳定性仍需单独验收。

每次修改记录具体命令、源版本、输出指纹、合成/真实来源和未验证项。`artifacts` 内报告与截图是本机证据，不上传用户数据；不得用编译成功或效果图替代真实运行和收信验收。

## 多人协作与资料保留

2026-11-02本轮同步先合入上游main（1f766817995e7f90755e8bc48a67f8e5f0e2834f）的四份知识文档更新，保留上游字节及历史；其中“特＋有效数字”指定澳门特码，与本轮未写玩法默认平码的更正相容。该短前缀已有解析路径，并补充防止“特肖/中特”被截取的回归断言。后续上传不能用旧知识文件覆盖这些更新。

解析草稿对比由Core的ParserComparison比较结构化结果，Storage在同一只读事务取配置/规则/经验/最多1000条消息后释放事务，WinUI只显示内存试算。禁止借对比调用Submit、Reclassify、提醒或自动保存规则。人工复核/退回/排除保留；切换账号或离页取消任务并关闭旧对比窗口。当前免安装客户端含此功能；旧安装包须在交付索引标记不匹配，不每次重打包。

同步前读取最新 `main`。保留 `docs/lottery-knowledge` 的原始规则、示例、年份表和功能对照，新增进展写到 ROADMAP，不用旧版本覆盖另一会话。规则冲突先记录，金额作用对象和默认玩法未明确时不得自行扩展。

源码提交不包含 `bin/obj/packages/artifacts/deliverables/local-only`、消息数据库、日志、备份、凭据、证书或安装包。删除历史文件前确认引用和后继文档，保留带日期的历史结论，不把旧实验重新标成当前状态。
