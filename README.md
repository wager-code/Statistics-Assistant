# 统计助手：手动粘贴识别与统计

Windows 桌面软件，使用 C#、WinUI 3 和 SQLite。你自行复制消息，粘贴到软件后识别、核对和统计。当前版本不连接微信，也不提供账号选择、自动接收、群监控或注入功能。

## 使用
1. 打开统计助手，在统计总览右侧新建或选择会话。
2. 在同页底部粘贴信息，选择每行一条或整段解析，点击“识别预览”。
3. 核对号码、金额和待处理项，点击“确认入账”。预览不会写库。
4. 按会话、日期、彩种和玩法查看累计、修正记录、导出 Excel。相同原文再次粘贴会询问是否追加；同次确认不会重复入账。
5. 在设置的“本地数据与备份”导入、备份或恢复。

会话可自定义名称及重命名；切换会话会清空未确认草稿。导航仅统计总览、消息记录、设置。

## 当前识别规则
仅新澳门和香港；未写彩种默认新澳门，未写玩法默认特码，明确平码/正码归平码。号码范围 1–49，重复项按次数累计。生肖需手选适用表。不明确的内容保留为待处理，不猜测金额。
详见[识别规则](docs/lottery-knowledge/rules.md)和[示例](docs/lottery-knowledge/examples.md)。旧记录的原文、初始结果、人工历史和金额不自动改写。

## 本地数据
数据沿用原路径：正常模式为 %LOCALAPPDATA%/WeChatMessageAssistant/data/manual-entry/messages.db；--portable 使用程序目录 data/manual-entry/messages.db。
保留原路径是为了继续使用已有记录。旧 messages.db、账号库和备份不移动、不删除、不自动认领。历史字段和数据库校验仍保留，避免破坏备份兼容性。消息及统计只保存本机，不自动上传。

## 构建与验证
需要 Windows x64、global.json 指定的 .NET SDK 和 Windows App SDK 编译环境。无需微信、微信指定版本、C++接入工具链或 MinHook。
```powershell
pwsh -NoProfile -File scripts/Build-FromSource.ps1 -RunManagedTests
pwsh -NoProfile -File scripts/Verify-V09.ps1 -ApplicationDirectory '<客户端输出目录>'
pwsh -NoProfile -File scripts/Prepare-Delivery.ps1 -ClientOnly
```
Verify-V09.ps1 沿用文件名，现只验证手动版。日常复用一份免安装客户端；构建前检查占用，不覆盖正在运行的程序。packages 和 obj 保留用于增量构建；用户数据库、备份和本地实测资料不参与源码清理或上传。
旧微信接入实现可通过 Git 历史查阅，当前源码及交付不再包含该功能。

[文档导航](docs/README.md) · [交接](docs/HANDOFF.md) · [后续计划](docs/ROADMAP.md)
