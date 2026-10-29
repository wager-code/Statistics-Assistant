# GitHub 替代接入核查与本轮开发

核查日期：2026-10-27，Asia/Shanghai。以下区分作者声明、源码检查和本机实际验证。

## 结论

在本轮检查的仓库中，尚未确认一个可直接用于当前微信 **4.1.2.17**、接收核心源码可审查、且符合本项目只读目标群范围的现成方案。这不等于 GitHub 上一定不存在其他方案。

较值得继续研究的是 [mosheng20205/WechatHook4.1.10.27](https://github.com/mosheng20205/WechatHook4.1.10.27)：确实存在原生接收实现和版本布局说明；其目标是 **4.1.10.27 x64**。不能将其偏移直接用于 4.1.2.17。全项目原生代码许可未确认，也不能原样启用其自动回复、数据库和全会话正文捕获功能。本轮没有下载、编译或加载这些第三方原生组件。

本轮已经独立实现它的 JSON 回调格式适配、目标群授权过滤、识别文本视图和只读版本比较。**适配测试成功不代表真实微信接收成功。**

## 候选对比

| 项目 | 检查到的事实 | 对当前项目的决定 |
| --- | --- | --- |
| [mosheng20205/WechatHook4.1.10.27](https://github.com/mosheng20205/WechatHook4.1.10.27) | 4.1.10.27 x64；有 AddMsg 接收 Hook、字段检查和异步回调；未发现覆盖整个原生项目的许可证 | 首选研究参考；版本不符且需要源头目标群过滤与恢复验证 |
| [aixed/WeChat-Hook](https://github.com/aixed/WeChat-Hook) | 当前 main 为 4.1.10.27；检查到的启动路径启动 HTTP/防撤回；没有核实到可用的普通消息接收安装链路；未发现全项目许可证 | 不凭项目标题认定能接收，不能直接替代 |
| [ttttupup/wxhelper](https://github.com/ttttupup/wxhelper) | MIT；多个 3.x 版本分支，含 dev-3.9.11.25；接收核心 sync_msg_hook.cc 可读 | 可参考完整接收/启停机制；没有核实到 4.1.2.17 支持 |
| [lich0821/WeChatFerry](https://github.com/lich0821/WeChatFerry) | MIT；已归档；当前文档适配 3.9.12.51；message_handler.cpp 有监听/取消监听源码 | 较完整的旧版架构参考，不能直接装到 4.x |
| [lyx102/WeChatHook](https://github.com/lyx102/WeChatHook) / [miloira/wxhook](https://github.com/miloira/wxhook) | Python 包装层 MIT；仓库含 wxhook.dll，未看到该 DLL 对应的 C++ 接收核心；两仓库随附 DLL 的 Git blob 相同 | 版本宣传不能替代原生源码和本机接收证据；不作为已审查的完整开源接收器 |
| [hero0913/wxhook](https://github.com/hero0913/wxhook) | 接收核心 receive_msg.cpp 可读；针对 3.9.12.56；未确认全项目许可证 | 旧版参考，不匹配当前客户端 |
| [EEEEhex/RevokeHook](https://github.com/EEEEhex/RevokeHook) | Config.json 确有 4.1.2.17 配置，但用途是防撤回/提醒 | 这些地址不是普通文本接收 ABI，不能拿来代替 |
| [zetaloop/BetterWX](https://github.com/zetaloop/BetterWX) | Unlicense；文档针对 4.1.15.56 附近，含系统通知/无障碍等补丁 | 没有证明其提供当前所需的全量目标群消息接收接口 |
| [saitomikuya/wxbot](https://github.com/saitomikuya/wxbot) | 4.1.2.17 Loader/Helper 与此前本地凤凰组件指纹一致 | 是同一底层组件来源，不能当成独立补救方案 |

GitHub 元数据只说明仓库状态/许可证识别结果，不能证明二进制安全、能登录或能接收免打扰群。本轮没有使用读取数据库密钥、内部消息数据库或绕过低版本登录限制的方案。

## 4.x 接收源码中实际发现的限制

固定参考提交：`713ec7d6f01d858e067a623c9bf2cda64d0d3e19`。

- [接收布局说明](https://github.com/mosheng20205/WechatHook4.1.10.27/blob/713ec7d6f01d858e067a623c9bf2cda64d0d3e19/docs/RECEIVE_MESSAGE_NOTES_4.1.10.27.md)将布局限定于 4.1.10.27，要求换版本重新确认。
- [实际实现](https://github.com/mosheng20205/WechatHook4.1.10.27/blob/713ec7d6f01d858e067a623c9bf2cda64d0d3e19/src/inline_weixin_dll_load.cpp#L3935)存在 vtable、字段 has-bit 检查与 AddMsg Hook 安装路径；这是源码证据，作者报告的实测尚未在本机复现。
- [回调构造](https://github.com/mosheng20205/WechatHook4.1.10.27/blob/713ec7d6f01d858e067a623c9bf2cda64d0d3e19/src/inline_weixin_dll_load.cpp#L3673)将普通消息 `msgsvrid` 固定为 0，将 `time` 填为 `GetTickCount64()`。因此没有可用于可靠去重的服务器消息 ID，也没有发送时间。
- 源码先复制正文再分类并回调，未按本项目的精确群 ID 在正文复制前过滤；不能直接启用到用户全部会话。
- 群消息原始正文可能保留成员前缀，发送者也可能退化为群 ID；需要保留原文和不确定性。

## 本轮实际完成的代码

- `src/HookResearchProbe/OpenHookCallbackDecoder.cs`：独立编写的格式解析器；先验证整个批次的结构/路由，只有目标群和文本类型匹配才把正文转成字符串。拒绝关键字段重复、计数不符、截断、多根、过大帧和未核实的非零 ID 格式。
- 保留原始正文；仅在成员字段与正文前缀精确一致时，生成去掉前缀的识别视图。普通聊天和 50 等超范围数字仍作为取得的文本保留，由识别层归入未归类。
- `CallbackSession.ReadOpenHook`：沿用明确同意、精确群 ID、撤销和授权代次；改目标后拒绝迟到回调。显示名“测试群”不冒充唯一群 ID。
- 相同正文的两次独立交付均保留。观察时间由调用者提供；发送时间保持空，消息 ID 保持空，自动金额累计资格保持 false。
- `OpenHookCompatibility` 和 `--open-hook-preflight`：只读 PE/版本比较，不加载 DLL。即使版本相同，也需本机指纹、ABI、群过滤和恢复验证，不能自动变为可注入。
- 修正现有 SDK 探针的计数语义：是否启用指针读取与是否实际复制过帧分开；IPC 请求、创建、初始化分开；没有观察到 TCP 监听不能再表达为已证明回环传输。

本轮未启动 HTTP 回调服务器，未执行新的微信注入，未向任何群发送消息，未将回调接入主程序数据库或金额总览。新解析器是管理端适配，不能认证一个未来回调发送方的身份，也不能约束第三方原生组件内部采集范围。

## 编译与实际测试

可复现命令（只运行自写合成测试、发布研究程序和只读文件比较）：

```powershell
pwsh -NoProfile -File scripts/Test-OpenHookAdapter.ps1
```

如果客户端文件位置变化，追加 `-ClientDll '完整的Weixin.dll路径'`。

| 验证 | 本轮结果 |
| --- | --- |
| 新回调适配测试 | 42 项通过，包括向现有号码识别器交付正文 |
| SDK 元数据/实际复制计数合成测试 | 18 项通过，不加载 SDK |
| 既有自写原生回调实验回归 | 30 项通过，只加载 NativeCallbackLab.dll |
| HookResearchProbe 发布 | 成功 |
| HookSdkConnectionProbe x86 发布 | 成功；本轮没有运行该程序加载 SDK |
| 活动报告共享读取回归 | 原共享冲突可复现，修复后的读取通过 |
| 本机文件比较 | 文件 4.1.2.17，对比源码 4.1.10.27；Blocker=SourceVersionMismatch；退出码 3 是预期拦截 |
| 真实微信消息、免打扰群、丢失/重复率 | 尚未验证 |

原始证据：`artifacts/logs/github-alternatives-2026-10-27.json`、`OpenHookAdapter.Tests.txt`、`SdkMetadata.Tests.txt`、`open-hook-native-regression.txt`、`open-hook-local-preflight.json`、`open-hook-validation-summary.json`。

## 当前接入阻碍和后续验收

原闭源 SDK 的实际结果是初始化返回 true、建立连接，但 ReceiveCallbacks=0、状态查询响应=0，未绑定目标 PID/群 ID。参见 [SDK 连接实验记录](HOOK-SDK-CONNECTION-RESULTS.md)。没有新依据时不重复同样注入。

接下来原生接入必须解决：针对选定客户端版本定位并核对 ABI/字段布局；在正文复制前绑定精确测试群 ID；去除所有发送/数据库/其他会话正文捕获路径；确认原生构建所需的 Windows SDK；完成启停/退出恢复验证。之后才由另一设备发送编号测试文本，对照主窗口切换、免打扰、同文多次、连续来信、暂停恢复和退出情况。保持观察时间与发送时间分开；没有真实稳定消息 ID 时，不启用自动金额统计。
