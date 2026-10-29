# 微信 Windows 系统通知接入可行性报告

2026-10-27 11:09（上海时间）更新：部署和运行身份现已验证成功，采用`Personal.NotificationProbe.ReadOnly`外部位置包身份，运行进程的GetPackageFullName与注册包一致。此前0x80073CFF和无身份EXE的问题记录是历史阶段；原包系列常规激活仍失败，未确认其内部原因。真实通知授权、微信可用通知与消息完整性仍未验证，因此微信接入可行性继续保持“无法确认”。见[最新验证记录](VALIDATION.md)。

日期：2026-10-27，当前结论：**无法确认微信接入可行性，不能声称实时读取微信群消息。**

## 官方接口结论

采用 `Windows.UI.Notifications.Management.UserNotificationListener`，只调用读取与权限方法：

- 清单声明 `uap3:Capability Name="userNotificationListener"`。
- 在前台 UI 线程、用户明确点击后调用 `RequestAccessAsync()`。
- 每次查询前后及投影时检查 `GetAccessStatus()`；`Denied` / `Unspecified` 不读取。
- `GetNotificationsAsync(NotificationKinds.Toast)` 返回当前通知集合；API 不支持传入目标应用过滤参数。
- 通过 `AppInfo.AppUserModelId` 精确筛选后，读取目标 `CreationTime`、ID、显示名及 `ToastGeneric` 文本元素。

本探针**要求 MSIX 包身份**，以清单能力和可部署身份作为验证基线；裸 EXE 模式主动拒绝开启读取。这是本实现的约束，不把未经验证的“所有无包身份调用必然失败”当作结论。MSIX 清单与身份已实现，但本机尚未完成注册。

Windows 权限并不局限于微信。全局快照进入进程时 OS 可能已封送通知对象，本程序只能在应用层保证不访问/解析/保存非目标正文，不能声称未接收到任何其他应用对象。这一范围在启动授权前已明确说明。

官方资料（2026-10-27 查阅）：

- [Notification listener](https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/notification-listener)：能力声明、UI 线程授权、当前 toast 快照、权限撤回时可能静默返回空列表。
- [uap3:Capability 清单定义](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/uapmanifestschema/element-uap3-capability-manual)：`userNotificationListener` 的 XML 命名空间及最低版本。
- [Single-project MSIX](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/single-project-msix)：WinUI 3 单项目 MSIX 配置。
- [Package a .NET app with MSIX](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/dotnet/package-app)：包身份与桌面应用打包。

## 本机结果分类

| 项目 | 结果 | 证据/限制 |
| --- | --- | --- |
| 源码与通知适配实现 | 已完成 | WinUI 3、官方 WinRT 调用、精确过滤 |
| Release 编译/MSIX 生成 | 成功 | 实际构建输出，存在缺失符号工具警告 |
| 未注册 EXE 启动 | 部分成功 | 进程有预期窗口标题且 Responding=True；未完成视觉验收 |
| MSIX 开发注册 | 失败 | 0x80073CFF，系统未允许当前未签名开发包 |
| Windows 用户授权 | 无法确认 | 未调用真实授权流程，未替用户授予权限 |
| 系统通知读取 | 无法确认 | 尚未具备已注册身份与用户授权 |
| 微信通知精确 AppUserModelId | 无法确认 | 开始菜单路径只是候选，不是实际通知来源证据 |
| 微信可见正文/群名/时间 | 无法确认 | 未采集真实微信通知；群名/发送者无可靠结构化契约 |
| 重复/遗漏/拒绝权限处理 | 代码与合成测试已覆盖 | 真实通知场景仍需手工验收 |
| Windows 11 | 未测试 | 当前机器为 Windows 10 |

当前没有“微信读取失败”的实测结论；失败的是包部署，不能据此推断微信本身不可接入。也没有任何真实消息读取成功结论。

## 观察边界

通知监听不是微信消息订阅。可能没有通知、消息预览关闭、客户端正在前台、群免打扰、系统设置、合并通知、通知被用户清除、两次轮询间出现又消失、身份不匹配或非 ToastGeneric 绑定。零条结果不能区分这些原因。

去重键包含来源、通知 ID、创建时刻与可见文本哈希。同一快照多次出现计为“重复观察”；通知被更新时保留新版本。同文的不同通知不直接合并。“快照消失”只表示两次完整成功快照中观察到移除，不是漏消息统计。暂停/部分错误会重置消失对照基线。

人工对照记录预计发送条数、对照起始后的新增通知版本及人工判断；通知合并/更新使二者不能直接相减得到漏消息数。没有可靠的上游消息总量时，遗漏数量保持未知。

## 下一步决策

完成 MANUAL-TEST.md，在本机导出不含正文的证据报告。若微信在已确认的配置下未提供可用 Windows 通知，记录“无可用通知”并停止自动接入验证。不得转向破解协议、注入进程、绕过权限或内部数据库读取。若只是身份、部署或权限未解决，结论应保持“无法确认”。

只有确认可用后才开展第二阶段主程序；即使观察成功，也只能宣称“读取本次可见的系统通知文本”，不能宣称完整捕获全部微信群消息。
