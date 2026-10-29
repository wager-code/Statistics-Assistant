# Windows 微信群消息助手

C# / .NET、WinUI 3、Windows App SDK、SQLite开发的Windows桌面消息管理工具。当前源码为V0.10.1；正常启动自动连接，读取群信息不再重复勾选，保留逐群监控选择。通用核对、来源追溯与独立NotificationProbe保留。

## 功能

- 仅接收本人开启监控的群的新文字，保存群开关并在重新启动后恢复。
- 取消接收总开关；自动尝试当前微信进程的群元数据，提供一个刷新按钮。高级实验默认收起；完整群名单和自动群名仍未验证。
- 已识别与未归类列表，保留原文、初始识别和人工纠正经验。
- 核对中心区分待核对、已复核、已排除；排除/恢复填写原因，历史保留修订与前后状态，发送者线索明确未核验。
- 核对Excel三张表、CSV消息行与完整JSON快照导出；界面最近100条不限制全量导出。
- 号码1–49与单项金额识别、按号码累计；尾组独立累计，不展开，不提供结算。
- 今天、指定日期、近7天/30天、自定义时间筛选、CSV/JSON导出。
- TXT/CSV/JSON预览导入、事务去重、SQLite备份恢复与数据清理。
- 接收状态、计数、最后入库时间及重试入口；持续消息期间定时刷新总览。

原生适配限已验证签名及精确文件指纹的微信4.1.10.27。自动群名、完整目录、私聊接收、系统关键词提醒及Windows11实测仍有未完成项，见验证记录。不能假设微信群的所有消息都能被完整获取。

## 构建

需要Windows x64、global.json指定的.NET SDK、Visual Studio2022 C++工具链和Windows SDK。当前原生脚本使用VS Enterprise的安装路径；其他环境需改为自己的实际工具链路径。缺少组件时会报错，不把未编译当作成功。

```powershell
pwsh -NoProfile -File scripts/Build-FromSource.ps1 -RunManagedTests
```

输出为新的artifacts/source-build-<id>/MessageAssistant。脚本先运行原生实验，生成匹配的组件指纹，再发布主程序；不复制用户数据，不自动启动微信。不要混用不同构建的DLL、宿主和生成清单。

```powershell
pwsh -NoProfile -File scripts/Verify-V09.ps1 -IncludeAudit -ApplicationDirectory '<输出的MessageAssistant目录>'
pwsh -NoProfile -File scripts/Build-Installer.ps1 -ApplicationDirectory '<同一目录>'
pwsh -NoProfile -File scripts/Build-Msix.ps1 -ApplicationDirectory '<同一目录>'
```

安装器按当前用户安装；MSIX未签名时不能视作已通过正式安装。默认数据在%LOCALAPPDATA%/WeChatMessageAssistant/data，--portable显式使用程序目录的data。升级/卸载保留消息数据。切换原生组件构建前先正常关闭旧助手并退出微信，再重新启动登录。

## 测试与文档

V0.10记录包括原有579项和新增53项核对合成检查、6组WinUI流程及安装载荷逐文件校验；V0.10.1本轮535项托管检查和最终6组界面流程通过。模拟检查不等于真实微信送达率；真实验证范围及未确认项分别记录。V0.10起数据库升级为schema3并先保留schema2备份，回退使用升级前备份，不能手工降低版本号。

V0.10.1操作变化与验证边界见[日常操作简化说明](docs/AUTOMATIC-WORKFLOW-V0.10.1.md)。正常界面恢复备份后自动连接其中已开启的群；旧V0.10说明中“恢复后关闭自动接收”的步骤只适用于旧版本。

- [使用说明](docs/ASSISTANT-V0.10.md)
- [验证记录](docs/ASSISTANT-V0.10-VALIDATION.md)
- [逐项验收清单](docs/USER-ACCEPTANCE-V0.10.md)
- [架构](docs/ARCHITECTURE.md)
- [通知接口可行性](docs/FEASIBILITY.md)
- [导入样例](samples/import)

本仓库只保存源码、测试、必要资产/依赖源码和当前文档。安装包、旧版本、数据库、日志、证书及构建缓存不上传。原生依赖MinHook的许可证随third_party/minhook提供；未复制许可证未确认的上游整套实现。
