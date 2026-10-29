# 闭源 SDK 连接实验的实际结果

日期：2026-10-27，Asia/Shanghai。用户已授权继续分阶段研究；以下不是接入成功报告。

## 结论

指定 Loader 可以初始化，指定 PID 注入 API 返回了该 PID，并观察到一次连接；但 **没有任何 Receive 回调**，没有通过目标 PID 握手，没有解析到测试群 ID，更没有读到微信正文。初始化或注入 API 返回值不能证明消息 Hook 安装成功。

## 原始实验记录

| 实验 | 原始 JSONL（artifacts/HookSdkConnectionProbe/） | 结果 |
| --- | --- | --- |
| 连接初始化首轮 | 3ed6593030e8455daefeb25d72355c7e.jsonl | 子进程初始化成功；父进程活动文件读取遇到 Windows 共享模式冲突；SDK 关闭/释放返回。此轮不能算完整父进程检查 |
| 修复共享读取后连接实验 | eeee5d16c0c6430f88a1a2b430ee830e.jsonl | 初始化/关闭/释放返回，子进程正常退出；0 回调。父进程曾误将没有 TCP 行识别为查询失败，已修正 |
| 首轮指定 PID 元数据实验 | 986ad55ac19b4438bd31b906015dfbf0.jsonl | Inject 返回 18652；Connect=1、Receive=0、Close=1；目标握手失败，退出 4 |
| 原始示例 IPC 前提对照 | 55f83692302b427e81bcefdb223219c7.jsonl | CreateNew 返回 0x800700B7：命名对象已存在；停止在 SDK 加载之前，未覆盖对象 |
| 只读状态查询诊断 | a743527f7971413fa403469a60cedd1b.jsonl | Inject 返回 18652；Connect=1、Receive=0、Close=1；固定只读状态请求被 API 接受但响应=0；目标握手失败，退出 4 |

最后一次实验的 Destroy 返回 true，Loader 释放调用返回，辅助进程无超时退出；目标进程 PID/启动时间一致。没有在常规模块枚举中看到已知 Helper 名称，但这不能证明没有手工映射组件或残留 Hook，也不能证明完整卸载。已观察到的 TCP 快照没有新增外部监听，不能由此证明 SDK 不外联或确定 IPC 传输机制。

已有命名对象仅做 33 字节只读对照：与公开示例常量不同，结尾为零；未记录实际内容，未修改对象，未确认所属进程或内部用途。证据为 `artifacts/logs/hook-existing-ipc-comparison.json`。

用户确认没有正式 SDK、授权初始化文档或开发者支持联系方式。目前缺少初始化协议或其他可验证的新机制，不重复无依据调用。

## 历史字段的准确解释

保留旧 JSONL 和 summary.json，不覆写原始证据：

- 旧 `CallbackPayloadDereferenced=true` 实际按“选择了元数据模式”赋值。本轮代码已改为 `CopiedMetadataFrames>0`，并新增 `MetadataPointerReadEnabled`。旧记录 ReceiveCallbacks=0、PacketCount=0，不能解读为真的读取了回调指针。
- 旧 `AllObservedListenersLoopback=true` 可以在监听列表为空时成立，不能解读为找到了回环监听。新记录分为 `NoObservedExternalListener`、`HasObservedLoopbackListener`，并明确 `ListenerSnapshotIsTransportProof=false`。
- 旧 `OriginalDemoIpc=true` 仅代表请求该模式。新子进程分别记录 Requested、Created、Initialized，避免把创建失败写成初始化成功。

## 本轮修复验证

SDK 元数据测试由 15 项扩充至 18 项，新增本进程合成内存回调的复制计数；真实 SDK 未加载。活动报告共享读取回归通过。x86 研究程序重新编译/发布成功，当前源码和发布文件已更新。

新的开源替代研究及回调适配见 [GitHub 核查报告](GITHUB-ALTERNATIVES-2026-10-27.md)。主程序自动接入仍关闭。
