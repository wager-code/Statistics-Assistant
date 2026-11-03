# 工程交接
当前入口 App.xaml.cs 固定启动手动工作台；不探测微信。MainWindow.ManualDashboard.cs 与 MainWindow.Paste.cs 管理粘贴、预览、会话和确认入账。Core/PastedBetParser.cs 解析，Storage/MessageService.Paste.cs 事务提交，MessageStore 管理 SQLite。

运行 scripts/Build-FromSource.ps1 -RunManagedTests，再用 scripts/Verify-V09.ps1 验证隔离 UI 流程。脚本沿用固定输出目录与文件占用保护。Prepare-Delivery.ps1 -ClientOnly 更新客户端索引。历史数据库字段和恢复校验不能当作无引用垃圾删除。

现行规则、兼容边界及本地数据路径见[主说明](../README.md)。不再维护自动接收和微信兼容性测试。
