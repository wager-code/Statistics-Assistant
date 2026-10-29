# GitHub 微信群消息助手相似项目调研

核查日期：2026-10-27，Asia/Shanghai。

## 结论

存在功能或接入方式类似的软件和库。本次核查16个主要公开仓库，并辨认一个wx4py的fork，未确认到同时具备“Windows10/11、当前微信版本可用、仅官方系统通知接入、所有已收消息保留、号码1–49与单项金额识别、人工纠正、日期金额总览”的现成开源客户端。

最接近桌面管理软件的是WXAUTO-MGT；可研究的Windows界面接入库是pywechat/pyweixin和wx4py；通知驱动的产品架构可参考两个Android项目。它们都不能仅凭README宣传认定在本机可用、实时完整、没有遗漏。

本轮只读取公开资料，不安装/运行外部项目，不登录或监测微信，不改变既有通知优先的接入范围。仓库作者宣称、源码观察、Issue用户反馈与本机实测分开记录；本机实测一栏对这些外部项目均为“未执行”。

## 核查范围与方法

通过GitHub连接器检索仓库，读取元数据、README、关键源码、Release及Issue；通过网页检索补充候选。检索词覆盖微信群监控、微信金额统计、号码金额、人工分类、wxauto、pywechat、WeChatFerry和UserNotificationListener。

下表星数和推送日期为本次API快照；推送日期换算成上海日期，可能仅是文档/标签变化，不能当成兼容性验证或稳定性证明。GitHub API未识别许可证不等于不存在许可证。原始精选元数据与关键证据在[同日证据JSON](GITHUB-RESEARCH-2026-10-27-evidence.json)。

## 候选对比

| 项目 | 平台与接入 | 相近能力 | 核实的限制与选择判断 | 星数 / 最近推送（上海日期） |
|---|---|---|---|---|
| [WXAUTO-MGT](https://github.com/jingyi0605/WXAUTO-MGT) | Windows，PySide6，配套HTTP接口 | GUI、群/联系人监听、SQLite、规则、备份；另有记账平台集成 | 无法独立运行。配套接口建议微信3.9；未确认本机微信4.x兼容。可借鉴软件结构，不等于已有49号码累计和人工纠错 | 285 / 2025-07-10 |
| [WXAUTO-HTTP-API](https://github.com/jingyi0605/WXAUTO-HTTP-API) | Windows，wxauto/wxautox界面自动化的HTTP封装 | 多对象监听、API、GUI服务管理 | README建议微信3.9；requirements依赖wxauto>=39.1.8及wxautox>=39.1.36。它的HTTP不是腾讯官方消息接口 | 268 / 2025-07-10 |
| [pywechat / pyweixin](https://github.com/Hello-Mr-Crab/pywechat) | Windows，pywinauto/UIAutomation | 新消息监听、多聊天窗口、获取文本 | README称支持3.9.12.x和4.1.6+；新版文档说明UI树不可见问题，旧讲述人方式已失效；群内发送人不能简单保证获得。候选接入研究，需版本和账号实测 | 2046 / 2026-09-26 |
| [wx4py](https://github.com/claw-codes/wx4py) | Windows，界面自动化 | 多群独立窗口监听、回调、导出 | README列出已测4.1.7.59/4.1.8.29，操作需前台，称无法取得发送人；4.1.9失败Issue仍open。不能当成支持任意微信4.x | 782 / 2026-04-11 |
| [wxauto](https://github.com/cluic/wxauto) | Windows，UIAutomation | 微信收发基础库 | 主README环境标的是3.9.x，并有用途限制说明；不能照搬旧教程认定适配4.x | 7402 / 2026-04-13 |
| [message-assistant](https://github.com/wsm0000/message-assistant) | Android，Flutter+通知访问 | 群筛选、关键词、静音、SQLite、历史、7日趋势 | 不是Windows软件；源码只保存命中规则的消息，与本项目所有已收消息保留的要求相反，必须调整消息管线 | 0 / 2026-08-02 |
| [WeChatMessageListener](https://github.com/ChengYull/WeChatMessageListener) | Android，NotificationListenerService+Room | 群/成员/消息明细、日期曲线、JSON导入导出 | 作者说明折叠通知可能只得1条、关闭通知无法统计、同秒同文去重可能合并。适合参考已获通知的统计方法，非完整聊天读取 | 0 / 2026-07-19 |
| [SmsForwarder](https://github.com/pppscn/SmsForwarder) | Android，APP通知转发 | 按规则转发通知至Webhook等目标 | 可作为手机通知桥接的研究对象；仍只有手机实际通知内容，需要手机与PC接收端，不能直接解决全量消息或号码金额规则 | 28600 / 2026-10-27 |
| [Wcf（UI版）](https://github.com/keeperhihi/Wcf) | Windows，pywinauto | 轮询、消息队列、统一模型 | 面向3.9.12的32位客户端。README明确TODO有突发消息丢失，监听会话列表范围外可能遗漏。不适合直接承担金额完整性要求 | 3 / 2026-03-09 |
| [WeChatFerry](https://github.com/lich0821/WeChatFerry) | Windows，注入/Hook | 接收消息、联系人、数据库等 | 已归档；源码README列sdk为注入启动模块，版本记录主要是3.9系列。与现有禁止注入/内部库的约定不符 | 6807 / 2026-07-10 |
| [wechatauto-replica](https://github.com/fanyuantaier/wechatauto-replica) | Windows，内部数据库解密轮询；发送走UIA/OCR | 增量监听、历史导出、多会话、水位 | 当前README写1.2.8.1并宣称测过4.1.15.53；同时明确数据库解密和进程内UIA热激活写入。不是纯系统通知，也不是纯界面读取；不纳入当前接入范围 | 542 / 2026-10-25 |
| [群聊拾遗](https://github.com/bluntvoice/wechat-chat-summary) | Windows，WeChatDataAnalysis本地API | 指定群/日期、全文搜索、趋势、历史报告 | 是历史数据分析与AI总结；需要另外的数据源，不是通知监听，不包含已确认的号码金额人工校正工作流 | 4 / 2026-10-17 |
| [TraceMemo](https://github.com/Wxw-Gu/TraceMemo) | Windows/macOS，本地微信数据库连接及Key获取 | 搜索、知识库、群日报、统计和自动化 | 产品形态接近数据工作台，数据源仍超出现有边界；未核实有49号码金额累计与纠错。仅参考UI/检索结构 | 713 / 2026-10-26 |
| [chatlog](https://github.com/sjzar/chatlog) | 原聊天数据工具 | 旧教程常见 | 当前README为移除通知：作者于2025-10-20移除了代码与历史；尽管API archived=false，不能当成仍有可用源码的维护项目 | 9179 / 2025-10-20 |
| [WeChat Keyword Listener](https://github.com/QianpengMa/WeChat-Keyword-Listener-) | Windows二进制工具，README指向本地DB数据 | 群筛选、关键词、通知、历史、连接开关 | 根目录只有README。v5.0为公开预发布、附件ZIP约130.6MB，无可审查实现。功能描述相似，但不属于可复用的公开源码基础 | 1 / 2026-10-05 |
| [NotificationListenerActionCenterApp](https://github.com/WindowsNotifications/NotificationListenerActionCenterApp) | C#/UWP，官方Windows通知API | 请求权限、读取Toast、通知列表 | 很老的通用代码示例，未证明微信兼容；没有群管理、号码金额、人工复核。与当前NotificationProbe技术路线接近，可供对照 | 8 / 2016-06-16 |

## 关键证据

### 1. 现成桌面界面不等于解决新版接入

WXAUTO-MGT有[2.0.0发布页](https://github.com/jingyi0605/WXAUTO-MGT/releases/tag/2.0.0)，API核查附件`Windows_x64_2.0.0.1.zip`存在；没有下载或执行。其README强调必须配套HTTP项目。后者[环境和依赖](https://github.com/jingyi0605/WXAUTO-HTTP-API/blob/main/requirements.txt)仍为3.9生态；管理界面的“智能记账”是对接其他平台，未发现能证明本用户清单语法和人工校正的实现。README旧链接的zj591227045仓库在API返回重定向，仓库ID与现jingyi0605相同。

### 2. 新版UIA接入的兼容性不能靠宣传保证

pywechat的[当前微信4.1说明](https://github.com/Hello-Mr-Crab/pywechat/blob/main/Weixin4.0.md)已不同于搜索引擎仍收录的旧版说明：旧“先开讲述人”方法被作者写为失效。源码确有[Monitor.listen_on_chat和listen_on_newMessages](https://github.com/Hello-Mr-Crab/pywechat/blob/main/src/pyweixin/WeChatAuto.py#L4279)，但文档约束包括窗口生命周期、会话可见范围、群成员名字对发送人提取的影响。

[pywechat #260](https://github.com/Hello-Mr-Crab/pywechat/issues/260)有用户报告检测新消息时发生掉线；[wx4py #19](https://github.com/claw-codes/wx4py/issues/19)报告4.1.9问题，核查时open，最近更新为2026-10-09上海日期。这些是用户反馈，不能推导所有账号都会出问题，也不能承诺无账号风险。

wx4py实际[listener源码](https://github.com/claw-codes/wx4py/blob/main/src/features/messaging/listener.py)围绕独立聊天窗口、可见消息项和轮询去重，并非微信官方消息流。搜索命中的`evanhuang365/wxauto`元数据明确是`claw-codes/wx4py`的fork，本报告使用上游，避免重复算作两个独立方案。

### 3. 未命中消息保留是本项目必须独立坚持的要求

Android message-assistant的[message_pipeline.dart](https://github.com/wsm0000/message-assistant/blob/main/lib/domain/services/message_pipeline.dart#L25)注释和分支都表明仅命中时持久化；matchResult为空直接return。拿来照搬会失去人工待归类样本。若借鉴架构，应先保留所有已授权收到的原文，再分类与提醒；解析失败也要形成可人工处理记录。

WeChatMessageListener的[通知源码](https://github.com/ChengYull/WeChatMessageListener/blob/master/app/src/main/java/com/example/wechatstats/WeChatNotificationListener.kt)检查微信包名、支持MessagingStyle及文本回退；原实现存在打印消息原文的debug日志。若未来借鉴，应移除正文日志并实现本项目的群组授权/不确定来源策略。其通知折叠和去重限制不能直接搬到金额业务中当作可忽略误差。

### 4. 仅有Release不等于源码可审计

关键词监听器[预发布v5.0](https://github.com/QianpengMa/WeChat-Keyword-Listener-/releases/tag/v5.0)确有ZIP附件。`releases/latest`返回404是因为它是prerelease，完整releases列表能够找到，不能据404写成完全没有发布。根目录只有README，所以接入实现、权限、数据外传和完整性均无法由源码确认，本轮未运行二进制。

### 5. Windows通知示例的实际价值与边界

[MainPageViewModel.cs](https://github.com/WindowsNotifications/NotificationListenerActionCenterApp/blob/master/NotificationListenerActionCenterApp/ViewModels/MainPageViewModel.cs#L50)确实调用RequestAccessAsync和GetNotificationsAsync；[清单](https://github.com/WindowsNotifications/NotificationListenerActionCenterApp/blob/master/NotificationListenerActionCenterApp/Package.appxmanifest#L27)声明userNotificationListener。它是机制示例，不是微信成功案例，也不能直接沿用其所有应用展示行为。

另查到[WindowsAppSDK #6172](https://github.com/microsoft/WindowsAppSDK/issues/6172)：用户报告未打包WinUI程序可查询通知但订阅NotificationChanged失败。该报告提示“本项目使用MSIX验证基线”不应被表述成所有未打包调用绝无可能成功；目前只是他人的特定环境报告，本机仍未验证。官方[Notification listener文档](https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/notification-listener)仍是权限与可读字段的依据。

## 对本项目的选择建议

1. 保留当前WinUI3软件、人工复核和金额模块。它们是独立的业务层，不需要为了换一个数据来源重写全部界面。
2. 按最初范围先完成Windows通知真实验证；上述通用C#示例可用于代码对照。通知路线不能保证每条群消息都有通知，也不能保证完整累计。
3. 若以后明确允许研究界面自动化，优先对照pywechat/pyweixin和wx4py，先验证本机微信版本/UI可见性，再做单群、快速连发、多群、同文不同事件、锁屏/最小化/重启和人工计数对照。没有足够证据前不写入正式金额累计。
4. 若愿意增加Android设备，可研究SmsForwarder通知桥接；依旧只代表已获得的手机通知，需要单独验证群名、正文、合并、去重和离线行为。这属于产品范围变化，本轮未实施。
5. 不引入WeChatFerry、数据库解密和进程改写路线；这与原项目约定不符。历史报告工具只参考页面组织，不据其“本地API”名称误认官方接口。
6. 任何候选都必须先验证事件身份和重复消息语义。目前手动输入按同文去重，不能原样作为实时监听的唯一键，否则两次真实发生的同文消息会少计。

复用前需逐项核对实际LICENSE与README附加文字，尤其wxauto用途限制、wx4py的AGPL标识与README商业限制、pywechat的许可证文本与API未识别状态。本报告仅记录公开文件事实，没有取得商业授权，也未作法律适用结论。

## 尚未确认

所有外部项目在本机微信上的可运行性、完整性、耗时、消息遗漏率、身份字段准确性及长期运行稳定性均未实测。未找到与用户11条样例、尾组语义、人工纠正和日期金额累计完全吻合的可验证现成开源实现；这只是本次公开检索结论，不是宣称GitHub上绝不存在其他项目。
