# 手动版结构
- MessageAssistant：WinUI 工作台，会话、粘贴预览、确认、记录、核对、规则和本地数据管理。
- MessageAssistant.Core：解析规则、模型、统计、时间范围、Excel 和审计传输。
- MessageAssistant.Storage：SQLite、手动会话、事务入账、纠正历史、备份恢复和固定对账快照。
- MessageAssistant.Setup：可选安装器。
- tests：手动识别与存储回归、核对、安装器及禁止接入微信的边界检查。

手动粘贴 → 只读预览 → 核对确认 → 事务写入 → 同范围统计/导出。
没有微信进程访问、接收服务、注入 DLL 或自动消息入口。Core/Storage 中旧消息身份、schema、历史分类与防重字段用于保存和验证既有数据。
