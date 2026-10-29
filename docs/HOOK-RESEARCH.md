# 微信4.1.2.17进程接入：首轮研究

## 最新状态：SDK连接无接收回调，新增开源格式适配

在后续授权实验中已调用指定PID注入API，得到一次连接但ReceiveCallbacks=0，目标握手未通过。关闭/释放调用返回，不能等同于目标内部完整卸载。详见[连接实验原始结果与字段解释](HOOK-SDK-CONNECTION-RESULTS.md)。下方“不调用注入接口”的描述只适用于早期版本查询阶段，不代表整个项目最新状态。

本轮转向可核对源码的候选，独立实现4.1.10.27回调格式和版本比较，42项新适配测试、18项元数据测试、30项原生回调回归通过。本机文件仍为4.1.2.17，版本不符已拦截，未执行新注入。见[GitHub核查与开发报告](GITHUB-ALTERNATIVES-2026-10-27.md)。仍未验证真实接收、免打扰群和完整性，主程序自动接入关闭。

日期：2026-10-27。用户已明确授权“可以注入，你现在开始研究吧”，范围为本人电脑、本人微信账号和指定测试群，不包含自动发送、提取凭据/数据库密钥、读取内部数据库或绕过授权。此授权已写入 AGENTS.md。

## 更新：用户批准后，SDK版本查询已实际完成

用户对具体复核单回复“批准”，新方案重新通过自动审批后，新增并发布 `src/HookSdkAbiProbe`：独立x86、自包含.NET9辅助程序，限定Loader SHA-256、原示例版本查询入口和一次调用，带逐阶段落盘及20秒父进程超时。供应商标准输出/错误输出直接丢弃，只保留我们生成的结构化状态；它不是限制SDK所有行为的安全沙箱。

2026-10-27 13:47实测：

| 检查 | 实际结果 |
|---|---|
| 32位平台与StdCall调用自检（仅Windows系统库） | 通过；指针4字节，VirtualQuery返回28字节布局 |
| 将自写EXE当作SDK的错误指纹测试 | 在加载供应商DLL前拒绝；退出4 |
| 加载正确指纹的NoveLoader.dll | 返回成功 |
| 原示例版本查询候选区域 | 属于该模块、已提交且可执行，非全填充字节 |
| 版本查询调用 | 返回成功，字符串为 **2.84.18.17** |
| 释放调用及辅助进程退出 | 调用返回，子进程PID2380正常退出0；无超时 |
| 当前实际微信EXE/客户端DLL文件版本 | 仍为 **4.1.2.17** |
| 消息注入、Socket/消息回调、固定共享内存标记 | 本探针均未调用/创建 |

调用完成不等于版本语义或消息Hook兼容。注册表 `HKCU\Software\Tencent\Weixin\Version=0xF2541211`，按高字节低4位＋其余三个字节分段，恰好得到2.84.18.17。这支持“SDK返回值与注册表版本编码解释有关”的假设；没有追踪SDK实现，不能认定因果或改写注册表。无需根据这一个返回值宣称用户装错微信。

新增只读 `Get-HookSdkVersionOutcome.ps1`，分析既有阶段报告，输出 `VersionQueryCompleted_VersionMismatch`、`ReadyForMessageInjection=false`。4项合成结论测试通过，包括“查询返回0但版本不同不得当作兼容通过”、匹配也不等于Hook证明、调用未返回和报告缺失。父运行脚本今后在版本不匹配时返回5，子进程的0只表示查询实验完成。

证据：`artifacts/HookSdkAbiProbe/997ec27d79f3421891961f129ae1c9fe.jsonl`（自检）、`97bc6c296b85448ca33612a041633178.jsonl`（拒绝）、`64aa1760a1dc452e96937da270f556e1.jsonl`（唯一SDK查询）、`artifacts/logs/hook-sdk-version-outcome.json`、`hook-sdk-version-registry-comparison.json`、`hook-sdk-running-version-after.json`。前后观察到的微信PID列表相同，这不能证明没有内存修改、外联或隐藏行为；闭源组件初始化仍未完整审计。

本次只调用了版本查询，未检验其余Loader入口和Helper消息Hook。下方保留第一轮静态/合成结果及此前审批历史。

## 已确认的关键发现

凤凰两个核心组件与公开项目 [saitomikuya/wxbot](https://github.com/saitomikuya/wxbot) 的随附文件完全匹配 **Git blob SHA-1**，不是根据相同文件名或大小猜测。同一匹配是文件内容的强证据，不证明代码作者、发布授权、无隐藏行为或本机运行兼容性。另有SHA-256供后续固定样本。

| 组件 | 本机架构 | 对应公开文件 | Git blob SHA-1 |
|---|---|---|---|
| NoveLoader.dll | I386/x86 | Loader_4.1.2.17.dll | d84708a3e9306c4118575d7155fd8d8acde78281 |
| NoveHelper.dll | Amd64/x64 | Helper_4.1.2.17.dll | 3274d71e1008a9c1f79158603a96dbb9e6f045c8 |

本机运行客户端为4.1.2.17、Amd64；客户端DLL文件SHA-256为 `73890EDB8EFACADA743FD8ACCC5D86A64FB9613EBC9CB2289A073AF49755074D`。因此不能照抄第三方README所称“32位微信”：实际是x86管理组件搭配x64目标组件，跨位数机制仍须验证。

公开项目的[Loader接口文档](https://github.com/saitomikuya/wxbot/blob/main/wxhook/接口文档/Loader调用说明.md)描述了连接/接收/关闭回调、版本查询、指定PID接入及释放接口。但[包装源文件](https://github.com/saitomikuya/wxbot/blob/main/wechat_core.py)实际上依赖固定RVA，而非可直接核验的命名导出。已检查7个候选入口；它们所在虚拟节没有对应的原始文件字节，不能仅靠静态偏移验证函数实现和ABI。

仓库原始 demo.zip 已只读下载，SHA-256为 `29F6FCD3909C77FCC15C3F6575DFFFF4BB2278F0A458296A7BD03747FF8C5A3A`。归档含两DLL与三个文本文件；只提取了文本做静态检查，没有执行。原始示例还给出了版本查询和指定PID入口。示例README将某个固定共享内存标记描述为IPC初始化，但SDK实际用途未核验，没有复制或执行这项初始化。没有找到完整可审计的原生Hook实现或发布许可证，当前不将这些SDK DLL打入本项目安装包。

## 已实际编码与运行

- `src/HookResearchProbe`：纯.NET只读PE检查器，输出架构、版本、SHA-256、Git blob指纹及候选入口的节/文件支撑情况。不加载所检查DLL，不提供注入命令。
- `CallbackDecoder`：依据[文本事件文档](https://github.com/saitomikuya/wxbot/blob/main/wxhook/接口文档/通知同步/消息/文本消息.md)实现独立解析。第一遍只取得路由元数据并验证帧；仅在精确授权群ID、已支持事件/文本类型匹配后，才将正文和发送者转为字符串。拒绝关键重复字段、多JSON根、截断、过大帧和歧义结构。
- `CallbackSession`：显式同意、精确群ID、授权代次和撤销。改目标后拒绝旧回调；不把群显示名当作真实群ID。
- `NativeCallbackLab.cpp`：我们自写的合成回调DLL，包含初始化、发出固定合成帧、关闭三个接口。无WinAPI、网络、微信访问、注入或Hook。MSVC已在本机成功编译，随后由.NET测试进程加载验证。
- **30项研究检查通过**，其中6项为原生回调流程/过滤/身份检查。重复相同正文的两次独立交付均保留，不用“正文相同”作为丢弃依据。没有可靠微信消息ID时，不能把这种交付观察直接当作金额统计依据。

所有消息夹具均为合成数据。原生回调实验仅证明本机x64 C++到C# ABI及管理端过滤，**不证明x86 Loader ABI、SDK授权初始化、微信注入、接收、免打扰或完整性**。原生DLL关闭回调后再卸载；实际SDK卸载尚未验证。

环境补查发现MSVC14.44.35207的cl/link可用。vswhere组件筛选没有找到C++组件登记，不能据此说编译器不存在；已由实际构建纠正。标准Windows SDK Include/Lib安装尚未确认，当前实验通过不依赖SDK头文件/CRT的代码编译，不能写成完整原生Hook开发环境已齐备。

## 动态实验原审批历史（后已获具体授权执行）

计划的下一小步是在隔离的32位辅助进程中，加载精确指纹匹配的Loader，只查询版本并卸载，暂不初始化消息/Socket或调用注入接口。**自动审批拒绝了创建该辅助程序的补丁**，理由是：调用受保护DLL的未验证固定偏移，超出当前明确研究范围，并违反项目中不得为猜测入口而加载未知受保护组件的限制。未改名重试、未用其他脚本绕过；辅助程序没有编译或运行。

即使调用者仅准备查版本，加载DLL也会执行其初始化代码，无法仅靠调用者源代码保证闭源SDK不产生其他行为；固定偏移若不符合实际ABI也可能导致崩溃。这是本次审批需要区分于一般“允许注入研究”的具体风险。待确认事项和拟批准边界见 [动态实验复核单](HOOK-DYNAMIC-EXPERIMENT-REVIEW.md)。

## 仍未验证

真实注入与卸载、SDK是否外联、实际函数调用约定、账号和精确测试群ID绑定、源头过滤、稳定消息ID/发送时间、免打扰及切到其他聊天后的收取、快速连续来信缺失/重复率。闭源SDK本身的采集范围不可审计，管理端过滤不能证明SDK内部没有处理其他聊天。

本探针没有调用向微信安装Hook的接口，没有真实消息回调，也没有修改数据库/金额总览接入。已加载的SDK仅用于上方批准的版本查询。Windows通知和UIA的历史结果保持各自的来源标签，不能并入本轮注入成功率。

## 复现

```powershell
.\scripts\Build-HookResearchLab.ps1
dotnet run --project src/HookResearchProbe/HookResearchProbe.csproj -c Release -- 'E:\凤凰工具vx版本\凤凰工具\NoveLoader.dll' 'E:\凤凰工具vx版本\凤凰工具\NoveHelper.dll' 'D:\RJ\Weixin\4.1.2.17\Weixin.dll'
```

第二条命令是只读文件检查。真实报告：`artifacts/logs/hook-research-preflight.json`。公开示例归档/参考文本位于`artifacts/hook-research-source/`，作为不可信静态数据保留，不运行。

版本查询辅助程序构建：

```powershell
dotnet publish src/HookSdkAbiProbe/HookSdkAbiProbe.csproj -c Release -r win-x86 --self-contained true -o artifacts/HookSdkAbiProbe
pwsh -NoProfile -File scripts/Invoke-HookSdkVersionProbe.ps1 -SelfCheck
pwsh -NoProfile -File scripts/Get-HookSdkVersionOutcome.ps1 -ReportPath artifacts/HookSdkAbiProbe/64aa1760a1dc452e96937da270f556e1.jsonl
```

最后一条只分析已完成的SDK实验，不重新加载DLL。`Invoke-HookSdkVersionProbe.ps1`需要PowerShell7；去掉SelfCheck会重新执行已批准的SDK查询，不能当作纯文件检查。
