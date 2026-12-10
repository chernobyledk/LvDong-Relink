# 组件来源与许可

本文件说明公开资料中的代码、运行库、外部适配对象和技术参考。它不改变任何上游项目的版权、许可证或商标权。

## 本项目代码

| 内容 | 许可与范围 |
| --- | --- |
| 自研 Viridis / Ameki 外围源码 | `Viridis` 下自研业务/协议/配置代码和 `Ameki` 下自研界面、设置、诊断代码，在有权公开的范围内采用 [MIT](LICENSE)。 |
| Hazel native-host 核心 | 启动器、C++ 引导 DLL、受保护载荷、密钥材料和私有生成脚本为闭源专有组件；MIT 不覆盖。完整正式版仅以编译运行件形式随包发布，核心源码和载荷生成材料不公开。 |
| 完整正式版 ZIP | 包含 `LvDong Relink.exe`、Hazel 编译运行件、Viridis 和 Ameki；按项目所有者确认的正式候选原样打包，不重新编译。 |
| 历史外围预览 ZIP | 仅作为 `v1.0-peripheral-preview` 的历史材料保留；包含 Ameki、Viridis 和演示/配置/诊断入口；`Hazel` 只有组件说明，不含核心运行件。 |
| 外围源码 ZIP | 只包含有权公开的外围源码、测试和构建说明；不含 Hazel 核心源码、载荷、密钥、私有历史或第三方桥本体。 |
| 品牌素材 | 标志以项目所有者提供的 SVG 为基础制作；ICO/PNG 为适配产物。品牌素材不自动适用 MIT。 |

## 随包运行库与 SDK

| 组件 | 许可与处理 |
| --- | --- |
| Node.js v26.13.0 Windows x64 | 便携运行时与官方同版 Windows x64 发行包的完整 `LICENSE` 随包，包含 Node.js 及其附带第三方组件的版权与许可。文件：`Viridis/runtime/NODE-LICENSE.txt`。[官方发行目录](https://nodejs.org/dist/v26.13.0/) |
| Microsoft WebView2 SDK 1.0.4370.26 | 保留 Microsoft SDK 的 DLL、LICENSE 和 NOTICE。用户需安装匹配的 WebView2 Evergreen Runtime。[SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26) · [部署说明](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution) |
| .NET Framework 4.8 | Windows 系统组件，不随包；按微软许可使用。 |

## 外部适配对象（不随包）

| 组件 | 许可与边界 |
| --- | --- |
| QQBridge v0.2.2-final | Derpyu520 上游。该版本采用 PolyForm Noncommercial 1.0.0；本体不随 LvDong Relink 发行。用户自行安装，商用/再分发前核对上游。[上游许可](https://github.com/Derpyu520/qq-bridge/blob/v0.2.2-final/LICENSE) |
| AstrBot 4.30.3 | AstrBotDevs 上游，作为外部反向 OneBot 服务单独安装；其代码和许可以不随包。[AstrBot](https://github.com/AstrBotDevs/AstrBot) |
| OneBot v11 | botuniverse 协议规范；本项目只实现兼容接口，不包含规范文本之外的上游实现。[OneBot v11](https://github.com/botuniverse/onebot-11) |
| 官方 QQ / QQNT | 腾讯的第三方客户端，用户自行安装和登录；本项目不包含其文件、账号或网络协议实现。 |
| DSH、Codex、Claude Code | 用户自行安装/登录的本机工具或服务；权限、费用和使用条款由用户与提供方处理。 |

## 技术参考与来源

以下项目在研发中提供公开设计、接口或工程参照。当前公开包没有包含其源码、二进制或运行依赖，也不表示这些项目为 LvDong Relink 背书：

- [SnowLuma](https://github.com/SnowLuma/SnowLuma)：早期最重要的技术研究参考，涉及客户端接入、会话生命周期、事件转换、OneBot 适配和控制台工作流。原仓库不可读取时使用[历史说明镜像](https://github.com/TomyJan/SnowLuma/blob/main/README.md)。LvDong Relink 不是其 Fork、改名分支、简单封装或直接移植。
- [OpenQQ · feijx3](https://github.com/feijx3/OpenQQ)：Windows 客户端生命周期与兼容性研究参照。
- [LuckyLilliaBot · linyuchen / LuckyLilliaDev](https://github.com/LuckyLilliaDev/LuckyLilliaBot)：事件解析、消息结构和适配层组织参考；上游项目清单列 linyuchen 为作者，见[项目清单](https://github.com/LuckyLilliaDev/LuckyLilliaBot/blob/main/package-dist.json)。
- [MiaoKo · Heximiao](https://github.com/Heximiao/MiaoKo)：OneBot v11 连接实践参考。
- [QQSafeChat](https://github.com/TheD0ubleC/QQSafeChat)、[qq-operations](https://github.com/treers2/qq-operations)、[AstrQQBridge](https://github.com/zhouwu97/AstrQQBridge)：早期 UIA 窗口定位、会话识别和操作确认参考。
- [NapCatQQ](https://github.com/NapNeko/NapCatQQ)、[Lagrange.Core](https://github.com/LagrangeDev/Lagrange.Core)、[acidify](https://github.com/LagrangeDev/acidify)：客户端接入、标准桥接和独立协议路线对照。

技术研究、设计启发、接口遵循与实际代码复用分开记录。若上游权利人认为公开资料中的来源说明或署名需要更正，请通过仓库问题渠道联系；在核实前不会把相关第三方代码重新许可为本项目 MIT。

## 历史研究说明

历史研究包含对部分 AGPL 上游的技术调查。独立重写的记录可作为技术来源证据；公开包不包含上述第三方代码，也不把第三方商标或项目名作为本项目品牌。项目负责人已确认本轮自有成果的发布范围，但这不构成对第三方代码、商标或平台条款的重新许可，也不表示腾讯或任何第三方平台为本项目作出授权、审查或背书。

## 安全与发行边界

- 公开包不包含 Hazel 核心源码、受保护载荷、私钥/密钥材料、真实账号配置、聊天数据或未授权第三方桥本体。
- Hazel 与完整版发行范围见[安全审查与发行范围](SECURITY-RELEASE-SCOPE.md)；外围 MIT 不覆盖 Hazel。完整正式版只含 Hazel 编译运行件，不含其源码或载荷生成材料。
- 外部软件的用户配置、令牌和账号由用户自行保管；不要提交到公开仓库或 issue。问题与建议请通过 [GitHub Issues](https://github.com/chernobyledk/LvDong-Relink/issues) 反馈，本项目不开设官方群聊。
