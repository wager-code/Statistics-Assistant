# 验证入口
- scripts/Test-Assistant.ps1：禁止微信依赖的边界检查、构建存储策略、解析/SQLite/会话/统计/Excel/核对/备份与安装器测试。
- scripts/Build-FromSource.ps1 -RunManagedTests：以上测试及手动客户端发布。
- scripts/Verify-V09.ps1 -ApplicationDirectory '<客户端目录>'：隔离粘贴工作流，含会话新建/重命名、预览只读、确认幂等、会话隔离、筛选及备份恢复。
- scripts/Prepare-Delivery.ps1 -ClientOnly：校验当前客户端哈希和 UI 结果后更新交付索引。

测试数据均为合成；真实消息、旧数据库及备份不用于测试。本机结果在被忽略的 local-only 与 artifacts 中，不把旧版本报告视为当前构建通过。
