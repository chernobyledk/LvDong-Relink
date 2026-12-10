# 致谢

LvDong Relink 不是从零出现的孤立作品。它继承了 Ivy Connect 的实践，也认真研究过 SnowLuma、OpenQQ、LuckyLilliaBot、MiaoKo 以及 OneBot 生态的公开成果。技术研究、设计启发、接口遵循与实际代码复用需要分开记录；以下感谢不改变各项目原有的版权和许可证。

## 技术研究与开源生态

**最特别的感谢献给 SnowLuma 的开发者与贡献者。** 早期研发对 SnowLuma 进行了深入的技术研究与代码结构分析。它在客户端接入、会话生命周期、事件转换、OneBot 适配和控制台工作流方面的公开成果，是 Relink 形成自身架构最重要的参考之一。我们不以强调自主研发为由淡化这段研究历史。与此同时，当前工程和公开发行包不包含 SnowLuma 的源码、二进制或运行依赖；LvDong Relink 不是 SnowLuma 的 Fork、改名分支、简单封装或直接移植。原仓库当前不可读取，历史说明可查阅公开镜像。

[SnowLuma 原仓库](https://github.com/SnowLuma/SnowLuma) · [SnowLuma 历史说明镜像](https://github.com/TomyJan/SnowLuma/blob/main/README.md)

- 感谢 **feijx3** 公开 **OpenQQ**，为 Windows 客户端宿主生命周期、兼容性检查、动作/事件边界的研究提供参照。[OpenQQ](https://github.com/feijx3/OpenQQ)
- 感谢 **linyuchen**、**LuckyLilliaDev** 项目组织及 **LuckyLilliaBot** 的贡献者公开事件解析、消息结构和适配层设计。上游项目清单将 linyuchen 列为作者。[LuckyLilliaBot](https://github.com/LuckyLilliaDev/LuckyLilliaBot) · [上游署名](https://github.com/LuckyLilliaDev/LuckyLilliaBot/blob/main/package-dist.json)
- 感谢 **Heximiao** 公开 **MiaoKo**，提供可对照的 OneBot v11 客户端绑定与连接生命周期实践。[MiaoKo](https://github.com/Heximiao/MiaoKo)
- 感谢 **Derpyu520** 的 **QQBridge**、**AstrBotDevs** 的 **AstrBot** 和 **botuniverse** 的 **OneBot v11** 规范。QQBridge 和 AstrBot 作为外部适配对象单独安装；QQBridge 本体不随包。[QQBridge](https://github.com/Derpyu520/qq-bridge) · [AstrBot](https://github.com/AstrBotDevs/AstrBot) · [OneBot v11](https://github.com/botuniverse/onebot-11)
- 感谢 **TheD0ubleC、treers2、zhouwu97** 分享 UIA 相关实践，帮助早期研究窗口定位、聊天区域识别和操作前核验。[QQSafeChat](https://github.com/TheD0ubleC/QQSafeChat) · [qq-operations](https://github.com/treers2/qq-operations) · [AstrQQBridge](https://github.com/zhouwu97/AstrQQBridge)
- 感谢 **NapNeko、LagrangeDev** 公开 NapCatQQ、Lagrange.Core 和 acidify，为客户端接入、标准桥接和独立协议路线的比较提供参照。[NapCatQQ](https://github.com/NapNeko/NapCatQQ) · [Lagrange.Core](https://github.com/LagrangeDev/Lagrange.Core) · [acidify](https://github.com/LagrangeDev/acidify)
- 感谢 **Ivy Connect** 的历史实践。它提供的 UIA 使用经验、模型和角色配置，是 LvDong Relink 备用模式与外围配置的基础。[Ivy Connect](https://github.com/chernobyledk/ivy-connect)

## 灵感与陪伴

感谢 **灰泽满**、**小松绿** 和 **雨纪** 在这段研发时间里带来的灵感、陪伴与精神支持。三个模块名是对他们的纪念：

- **Hazel** 纪念灰泽满，用于核心接入模块。
- **Viridis** 纪念小松绿，用于业务与连接模块。
- **Ameki** 纪念雨纪，用于桌面界面模块。

也感谢 **天宫心（天宮こころ）** 的公开直播陪伴了不少研发的日子。[天宮こころ · にじさんじ](https://www.nijisanji.jp/talents/l/kokoro-amamiya)

## 测试与反馈

感谢 **“这样好..”** 在测试期间抽出时间配合验证，帮助发现界面、连接和反馈中的问题。群昵称是否公开以本人最终许可为准；本版先使用公开显示名，不在未确认许可时展示完整群昵称。

也感谢所有匿名参与测试的群友。你们提供的实际客户端版本、操作步骤、出错环节和脱敏反馈，让项目能够把“能打开”推进到“能核对、能恢复、能解释”。任何真实账号、群号、聊天内容和个人资料都不会作为致谢素材公开。

## 技术与精神支持的边界

- 上述项目的作者和贡献者提供了技术研究、公开设计、协议规范或测试反馈，不等于为 LvDong Relink 的功能、稳定性、安全性或发行授权作背书。
- 公开包只包含有权公开的外围自研代码、Hazel 编译运行件和随包第三方运行库。Hazel 核心源码、受保护载荷、密钥材料、私有配置和未授权第三方代码不随公开包发布。项目负责人已确认本轮自有成果的发布授权；该授权不表示腾讯或第三方平台为本项目作出授权、审查或背书。
- QQ、QQNT、QQBridge、AstrBot、Codex、Claude Code、DSH 等名称和商标归各自权利人所有。LvDong Relink 是独立第三方项目，与腾讯不存在隶属关系。

感谢所有使用者、测试者、前人项目开发者和开源社区。项目仍有不足，欢迎基于实际版本、可复现步骤和脱敏信息提出问题与改进建议。
