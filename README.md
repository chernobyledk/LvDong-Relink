# LvDong Relink

![LvDong Relink](assets/lvdong.png)

**独立接入，自由连接，模块化扩展。**

LvDong Relink 是面向 Windows QQNT 的模块化客户端接入与机器人集成框架。Hazel 负责原生客户端接入、会话生命周期和动作／事件适配，Viridis 负责按账号的消息处理、任务调度、白名单、AI 与外部生态连接，Ameki 提供单窗口桌面管理、可视化操作和故障诊断。

项目希望降低 QQ 与 QQBridge、AstrBot、通用 OneBot、AI 服务和本机工具之间的集成成本，同时保留一条不依赖外部 OneBot 服务的自主接入路径。它不是腾讯官方产品，也不实现完整的腾讯 QQ 网络协议；自研范围是客户端接入与协议适配层。

> **当前发行状态。** 当前正式版是 **LvDong Relink v1.0**，即 `LvDong-Relink-v1.0-Full-win-x64.zip`，包含 Hazel native-host 编译运行件、Viridis 和 Ameki，根目录为 `LvDong Relink.exe` + `Hazel/` + `Viridis/` + `Ameki/`；QQBridge 本体不随包。`v1.0-peripheral-preview` 是**历史外围预览**，不含 Hazel 运行件，不能代替正式版；`Peripheral-Source` 是外围源码包，也不含运行核心。Ivy Relink 私有研发线及完整研究资料永久保持私有。

**快速入口：** [下载与版本说明](DOWNLOAD.md) · [正式版 Release](https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0) · [问题反馈](https://github.com/chernobyledk/LvDong-Relink/issues) · [中文使用教程](USER-GUIDE.zh-CN.md) · [English README](README.en.md) · [功能对照](FEATURE-COMPARISON.md) · [已知问题与验证范围](KNOWN-ISSUES.md) · [更新日志](CHANGELOG.md) · [致谢](ACKNOWLEDGEMENTS.md) · [第三方许可](THIRD-PARTY-NOTICES.md) · [安全审查与发行范围](SECURITY-RELEASE-SCOPE.md)

## 项目定位

LvDong Relink 由三个边界清晰的模块组成：

| 模块 | 定位 | 主要职责 |
| --- | --- | --- |
| **Hazel** | 自研核心接入 | 在用户授权的官方 QQNT 客户端进程中完成会话取得、账号核验、消息接收与发送适配。完整运行件为闭源编译组件，源码和载荷保存在 Ivy 私有研发线。 |
| **Viridis** | 业务与连接 | 每个账号独立的管理器、事件路由、双向白名单、发送队列、去重、桥接协议、AI 直连、本地命令、诊断和权限隔离。 |
| **Ameki** | 桌面控制台 | WinForms + WebView2 的单窗口工作台：账号中心、会话、外部连接、AI、角色资料、老年备用模式、开发者诊断和托盘。 |

### 不是什么

- **不是腾讯官方项目**，与腾讯不存在隶属、授权或背书关系。
- **不是 SnowLuma 的 Fork、改名分支、简单封装或直接移植。** 当前工程和发行包没有包含 SnowLuma 源码、二进制或运行依赖。SnowLuma 的公开成果是早期最重要的技术研究参考之一；技术路线研究、接口对照与代码复用是不同层面的事情，详见[技术渊源](#技术渊源与相关项目)。
- **不是完整的 QQ 网络协议实现。** QQ 网络通信由官方 QQNT 客户端负责；Relink 自研的是客户端接入、会话适配和对外协议层。
- **不是一个只负责转发 OneBot 的外壳。** 当前完整正式版有自己的 native-host 接入路径；OneBot、QQBridge 和 AstrBot 是可选的生态兼容入口，不是核心的前置替代。

## 技术架构

```text
官方 QQNT 客户端
        │  受控进程 / 会话事件
        ▼
Hazel  native-host（启动器 + 引导 DLL + 受保护载荷）
        │  动作 request / 事件 event / 生命周期
        ▼
Viridis  每账号 manager（HTTP + WebSocket）
        ├── 白名单 / 配额 / 队列 / 去重 / 停止回执
        ├── QQBridge / AstrBot / 通用 OneBot
        ├── AI 直连（API / DSH / Codex / Claude Code）
        └── 诊断、日志、任务和链路状态
        │
        ▼
Ameki    单窗口桌面工作台（WinForms + WebView2）
```

关键设计：

- **账号进程隔离**：每个账号有独立的 manager 和 QQ 实例；停止、失败和重连不会自动影响其他账号。
- **账号与会话核验**：在取得会话前核对账号、PID、启动时间和会话代次；过期结果不能落到新会话。
- **按账号配置**：白名单、发送额度、管理员命令、AI 配置、角色资料、桥接设置和诊断分别保存。
- **明确的停止语义**：停止会撤销监听、清空/取消队列并等待在途工作；结果未知的动作不会自动重发。
- **协议分层**：内核只处理客户端会话和消息元素；业务规则、命令、模型和外部协议在 Viridis；桌面交互在 Ameki。

## 主要功能

### 账号、会话与消息

- 单窗口账号中心：多账号卡片、启动/停止、切换会话、独立状态和独立队列。
- 会话列表、联系人/群聊切换、按号码选择、历史消息分页。
- 普通文字、原生 @、引用回复、图片/GIF、QQ 表情、表情包、拍一拍。
- Markdown、JSON 卡片、XML 卡片；实际呈现取决于 QQ 客户端、对端和适配路径。
- 双向白名单，支持全部会话、指定群、指定个人或组合限制；可设置每账号发送额度。
- 发送任务队列、取消排队任务、在途结果标记和防重复回复。

### 外部生态

- **QQBridge**：连接用户自行安装的上游 QQBridge（核验过 `v0.2.2-final`），走本机正向 HTTP/WebSocket；QQBridge 本体不随包。
- **AstrBot**：连接用户自行安装的 AstrBot（核验过 `4.30.3`），使用反向 WebSocket，要求非空独立令牌；提供原控制台入口。
- **通用 OneBot v11**：可使用受支持的本机 HTTP/WebSocket 程序，具体动作、事件和媒体能力按对端核对。
- 外部控制台保留第三方原登录页；QQBridge 令牌由用户在原页面输入，AstrBot 首次密码由用户自行管理。

### AI 与角色

- 多模型 AI 直连：标准 Chat / Responses 兼容 API，也可配置本机 DSH、Codex、Claude Code 入口。
- 按账号保存多组 API 地址、密钥和模型配置；支持具有兼容模型列表的 API 服务。
- Effort 思考强度：按服务地址、协议和模型匹配；未知模型或服务会拒绝不适用的档位。
- 三类 Markdown 资料：行为与表达、原有记忆、新增记忆；可独立查看、替换、重载、清除，并设置保留轮数和群聊 @ 规则。

### 桌面与运维

- 正常模式与 Windows UI Automation 老年备用模式。
- 一键自动诊断：模块状态、账号/会话、队列、健康年龄、协议证明和固定代码时间线。
- 诊断报告默认只读、脱敏，可复制或导出 Markdown、TXT、JSON。
- 托盘运行、暂停自动化、完全退出三个独立操作。
- 安全边界：仅监听本机回环地址；随机生成桌面/桥接凭据；分离角色；拒绝浏览器 Origin 和非本地 Host；命令管理员策略只接受桌面凭据；内嵌控制台限制来源并按当前账号选择实例。

## 当前正式版、历史预览与外围源码

| 能力 | 当前正式版（v1.0） | 历史外围预览（v1.0-peripheral-preview） | 外围源码 ZIP |
| --- | --- | --- | --- |
| 版本状态 | 当前稳定版 | 历史材料，只读保留，不再更新 | 源码参考，不是可运行产品 |
| Hazel native-host 完整运行件 | 有 | **无**（只有组件说明） | **无**（只有说明/构建边界） |
| 正常模式 QQ 账号托管与收发 | 有，已完成三条授权真实文字测试 | 不可用 | 不可用 |
| 多账号 UI、会话/白名单/队列界面 | 有 | 有界面和演示 | 有源码 |
| QQBridge / AstrBot / OneBot | 有适配入口；外部软件另装 | 有设置/界面，无 QQ 会话源 | 有适配源码；外部软件另装 |
| AI 直连、Effort、角色资料 | 有 | 可查看/配置，无正常 QQ 会话 | 有源码 |
| 老年备用模式（UIA） | 有入口；完整真机矩阵待验收 | 有入口；受客户端条件限制 | 有源码 |
| 诊断、日志、导出 | 有 | 有演示/只读入口 | 有源码 |
| 公开源码 | Hazel 闭源；Viridis、Ameki 外围自研源码 MIT | 外围文件；不含 Hazel | Viridis、Ameki 外围自研源码 MIT |
| 公开软件包 | `LvDong-Relink-v1.0-Full-win-x64.zip`（当前正式版） | `LvDong-Relink-v1.0-Peripheral-Preview-win-x64.zip`（历史） | `LvDong-Relink-v1.0-Peripheral-Source.zip` |

当前正式版为 v1.0 Full；旧外围预览只作为历史材料保留在 `v1.0-peripheral-preview`，不随 v1.0 上传；外围源码 ZIP 仅供审阅/构建，不含 Hazel 运行件。QQBridge 本体不随任何包发行。

## 截图与演示

以下截图来自演示账号或脱敏验收环境，账号和内容均为虚构。

![运行总览，演示账号](assets/overview.png)

![账号中心，演示账号](assets/account-center.png)

![AI 直连与 Effort，演示配置](assets/ai-direct.png)

![角色与上下文，虚构资料](assets/roles.png)

![自动诊断，演示环境](assets/diagnostics.png)

演示视频随发行资料提供，不包含在源码包中。功能测试和脱敏范围见发行资料的《功能测试及脱敏检查报告》。

## 技术渊源与相关项目

**特别感谢 SnowLuma 的开发者与贡献者。** 早期研发对 SnowLuma 做了深入的技术研究与代码结构分析。它在客户端接入、会话生命周期、事件转换、OneBot 适配和控制台工作流方面提供的公开成果，是 Relink 形成自身架构的重要参考。我们不以“自主研发”为由淡化这段研究历史；同时，当前工程和公开包没有包含 SnowLuma 源码、二进制或运行依赖，Relink 也不是其仓库的 Fork、改名分支、简单封装或直接移植。原仓库当前不可读取，历史说明可查阅公开镜像。[SnowLuma 原仓库](https://github.com/SnowLuma/SnowLuma) · [SnowLuma 历史说明镜像](https://github.com/TomyJan/SnowLuma/blob/main/README.md)

| 项目与维护者 | 关系 | 实际贡献／边界 |
| --- | --- | --- |
| [SnowLuma · SnowLuma 项目团队](https://github.com/SnowLuma/SnowLuma) | 早期重点技术研究 | 会话生命周期、事件转换、OneBot 适配和控制台工作流的重要参考；公开包不包含其代码或运行依赖，不是 Fork |
| [OpenQQ · feijx3](https://github.com/feijx3/OpenQQ) | 技术启发 | Windows 客户端宿主生命周期、兼容性检查、动作/事件边界的研究参照 |
| [LuckyLilliaBot · linyuchen / LuckyLilliaDev 项目组织及贡献者](https://github.com/LuckyLilliaDev/LuckyLilliaBot) | 事件与适配设计参照 | 事件解析、消息结构和适配层组织；上游项目清单列 linyuchen 为作者。当前包未附带其代码 |
| [MiaoKo · Heximiao](https://github.com/Heximiao/MiaoKo) | OneBot 连接实践参照 | OneBot v11 客户端绑定和连接生命周期研究 |
| [QQBridge · Derpyu520](https://github.com/Derpyu520/qq-bridge) | 外部适配对象 | 本机正向桥接、鉴权、控制台和请求回传；用户自行安装 |
| [AstrBot · AstrBotDevs](https://github.com/AstrBotDevs/AstrBot) | 外部适配对象 | 反向 OneBot v11 适配、控制台与消息回执；用户自行安装 |
| [OneBot v11 · botuniverse](https://github.com/botuniverse/onebot-11) | 接口规范 | 事件、动作、消息段和 HTTP/WebSocket 边界 |
| [QQSafeChat · TheD0ubleC](https://github.com/TheD0ubleC/QQSafeChat)、[qq-operations · treers2](https://github.com/treers2/qq-operations)、[AstrQQBridge · zhouwu97](https://github.com/zhouwu97/AstrQQBridge) | UIA 技术启发 | 窗口定位、聊天区域识别、操作前核验的早期研究 |
| [NapCatQQ · NapNeko](https://github.com/NapNeko/NapCatQQ)、[Lagrange.Core · LagrangeDev](https://github.com/LagrangeDev/Lagrange.Core)、[acidify · LagrangeDev](https://github.com/LagrangeDev/acidify) | 路线对照 | 客户端接入、标准桥接和独立协议路线的工程比较 |
| [Ivy Connect · chernobyledk](https://github.com/chernobyledk/ivy-connect) | 自研前身 | UIA 备用模式、模型和角色配置迁移的历史基础 |

技术研究、接口遵循和实际代码复用分开记录。公开发行的是有权公开的外围自研代码；Hazel 核心源码、受保护载荷、密钥材料和私有研究不随公开包发布。第三方软件和协议由原项目维护，适用各自许可。

## 安全与运行依赖

- **网络边界**：HTTP/WebSocket 仅监听 `127.0.0.1`；校验本机 Host，拒绝浏览器 Origin 和非本地请求。
- **凭据**：桌面令牌与桥接令牌分离，使用加密随机值；桥接令牌轮换会关闭旧桥会话；示例不提供固定默认令牌。
- **权限**：命令管理员策略、白名单、配额和诊断按角色/账号隔离；桥凭据不能修改管理员策略；请求中的多账号/代次字段一并校验。
- **桌面**：WebView2 控制台限制导航、来源和资源；第三方登录保留在原页面，令牌由用户输入。
- **运行环境**：Windows x64；.NET Framework 4.8；包内便携 Node.js 26.13.0；WebView2 SDK/加载器随包，Evergreen Runtime 系统安装；完整核心 DLL 使用静态 C++ 运行库，仅依赖系统 `bcrypt.dll` 和 `KERNEL32.dll`。
- **第三方**：官方 QQ、QQBridge、AstrBot、Codex、Claude Code、DSH 等均由用户单独安装。QQBridge 本体不随包；QQBridge `v0.2.2-final` 采用 PolyForm Noncommercial 1.0.0，商用或再分发前须自行核对许可。

## 项目现状与不足

项目开发周期较短。当前已经完成基础功能、多轮实验、项目负责人真实环境人工测试、三条授权 Hazel native-host 普通文字测试以及安全/模拟回归，但**尚未经过充分的长期稳定性测试和大规模兼容性验证**，仍可能存在缺陷和不足。不同 QQNT 构建、客户端更新、UIA 可访问性、第三方桥版本、模型服务和网络环境都可能影响结果。我们不承诺绝对稳定、全部版本兼容或账号绝对安全；请先在小范围、可恢复环境中验证，并保留客户端原状态。

具体验证来源和逐项待验收内容见[已知问题与验证范围](KNOWN-ISSUES.md)。已连接、动作已受理、对端已收到是不同层级的结果；发送结果未知时先核对对端，不要自动重试。

## 验证边界

请把以下三类结论分开看：

- **文件完整性验证**：SHA-256、ZIP CRC、解包后的目录和文件数量，只能证明下载文件完整、可解压，不等于程序可运行、功能正常或账号可用。
- **人工功能测试**：项目负责人真实环境测试、三条授权 Hazel native-host 普通文字测试，以及 UI/安全/模拟回归，只覆盖当时环境、账号和操作步骤，不等于长期稳定性。
- **长期稳定性测试**：目前尚未充分完成；180 秒 Mock 短时运行和合成回归不是长期稳定性测试，也不能替代多账号、长时间、真实媒体/卡片、真实重连等验收。

## 获取、构建与许可

- **当前正式版**：从 [v1.0 Release](https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0) 下载 `LvDong-Relink-v1.0-Full-win-x64.zip`。下载与校验步骤见[下载与版本说明](DOWNLOAD.md)。
- **历史外围预览**：`LvDong-Relink-v1.0-Peripheral-Preview-win-x64.zip` 只保留在 [v1.0-peripheral-preview](https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0-peripheral-preview)，不含 Hazel 运行件，仅作历史材料。
- **外围源码**：`LvDong-Relink-v1.0-Peripheral-Source.zip`，MIT；不包含 Hazel 核心源码、私有载荷、密钥和第三方桥本体。
- 构建说明：[BUILD.md](BUILD.md)。第三方许可见[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

**许可边界：** Hazel 核心是闭源编译组件，MIT 不覆盖其源码、载荷生成材料或品牌素材；**Viridis、Ameki 外围自研源码采用 MIT 许可证开放**。Hazel 只以编译运行件形式发布，源码、载荷生成材料和私有研究保持私有。

## 问题反馈

本项目**不开设官方群聊**。问题、缺陷和建议请通过 [GitHub Issues](https://github.com/chernobyledk/LvDong-Relink/issues) 提交，并附上版本、Windows 版本、复现步骤和脱敏诊断摘要。不要公开真实账号、群号、聊天原文、API Key、Token 或未脱敏截图。

## 致谢

感谢 SnowLuma、OpenQQ、LuckyLilliaBot、MiaoKo、QQBridge、AstrBot、OneBot 及 UIA 相关项目的开发者。也感谢灰泽满、小松绿、雨纪、天宫心以及参与测试的群友。Hazel、Viridis、Ameki 三个模块名分别纪念灰泽满、小松绿和雨纪。[完整致谢](ACKNOWLEDGEMENTS.md)

> 这不是腾讯官方产品，与腾讯不存在隶属关系。QQ、QQNT 及相关商标归其权利人所有。
