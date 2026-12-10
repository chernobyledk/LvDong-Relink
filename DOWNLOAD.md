# LvDong Relink 下载与版本说明

更新日期：2026-12-10  
当前正式版：`v1.0`  
仓库：<https://github.com/chernobyledk/LvDong-Relink>

## 1. 先选对包

| 包 | 当前状态 | 是否包含 Hazel 运行件 | 用途 |
| --- | --- | --- | --- |
| `LvDong-Relink-v1.0-Full-win-x64.zip` | **当前正式版** | 有 | 正常安装和使用的完整产品 |
| `LvDong-Relink-v1.0-Peripheral-Preview-win-x64.zip` | 历史外围预览（`v1.0-peripheral-preview`） | 无 | 只用于查看历史界面、配置和演示；不能完成正常 QQ 托管 |
| `LvDong-Relink-v1.0-Peripheral-Source.zip` | 外围源码 | 无 | 审阅/构建 Viridis、Ameki 外围代码；不含 Hazel 核心 |

完整正式版和外围预览不是同一个产品。**需要正常 QQ 账号托管时，请使用 Full 包。**  
外围源码包不含 Hazel 运行件，不能直接当作可运行产品。

## 2. 下载地址

- 当前正式版 Release：<https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0>
- 完整正式版 ZIP：<https://github.com/chernobyledk/LvDong-Relink/releases/download/v1.0/LvDong-Relink-v1.0-Full-win-x64.zip>
- 外围源码 ZIP：<https://github.com/chernobyledk/LvDong-Relink/releases/download/v1.0/LvDong-Relink-v1.0-Peripheral-Source.zip>
- SHA-256 清单：<https://github.com/chernobyledk/LvDong-Relink/releases/download/v1.0/SHA256SUMS.txt>
- 历史外围预览（仅历史材料）：<https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0-peripheral-preview>

只从上述 GitHub Release 或仓库提供的链接下载。QQBridge、AstrBot、Codex、Claude Code、DSH 等外部程序由用户自行从各自上游安装。

## 3. 校验下载文件

在 PowerShell 中计算 SHA-256：

```powershell
Get-FileHash .\LvDong-Relink-v1.0-Full-win-x64.zip -Algorithm SHA256
```

将结果与 Release 附件 `SHA256SUMS.txt` 中的对应条目比对。当前 Full ZIP 的 SHA-256 为：

```text
4E973099E66910AF26DFECDE858EA20961D8FCDB33792ECF3A6AF975B4A8725D
```

**文件完整性验证只证明下载文件完整、可解压，不等于程序可运行、功能正常或账号可用。** 功能验证和长期稳定性验证的范围见[已知问题](KNOWN-ISSUES.md)。

## 4. 解压与首次启动

1. 将 Full ZIP 完整解压到有写权限的新目录；不要在 ZIP 预览窗口里直接运行。
2. 根目录应包含：
   - `LvDong Relink.exe`
   - `Hazel/`
   - `Viridis/`
   - `Ameki/`
3. 双击 `LvDong Relink.exe`。
4. 在「常用设置」选择官方 `QQ.exe`；在「账号中心」刷新或填写你有权使用的账号。
5. 首次使用建议在独立测试目录和可恢复的测试账号上进行；同一账号已有登录实例时，先正常退出该实例。
6. 关闭窗口可能收进托盘；完全退出请使用「当前账号设置 → 退出软件」或托盘菜单「完全退出」。

完整步骤、外部桥、AI、角色、UIA 和诊断说明见[中文使用教程](USER-GUIDE.zh-CN.md)。

## 5. 系统要求

- Windows 10/11 x64
- .NET Framework 4.8（Windows 系统组件）
- 官方 QQNT 客户端（用户自行安装并登录）
- 完整正式版包内带便携 Node.js 26.13.0，不需要另装
- WebView2 SDK/加载器随包；内嵌第三方控制台需要 WebView2 Evergreen Runtime
- QQBridge、AstrBot、Codex、Claude Code、DSH 等外部程序单独安装

## 6. 许可证与来源

- **Hazel 核心是闭源编译组件**，只随完整正式版发布编译运行件；源码、载荷生成材料、密钥和私有研究不公开。
- **Viridis、Ameki 外围自研源码采用 MIT 许可证开放**；MIT 不覆盖 Hazel 核心、第三方组件、QQ/QQNT 商标或品牌素材。
- QQBridge 本体不随包；`v0.2.2-final` 使用 PolyForm Noncommercial 1.0.0，商用或再分发前核对上游。
- 详细许可见 [LICENSE](LICENSE) 和 [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md)。

## 7. 验证边界

- **文件完整性**：SHA-256、ZIP CRC、解包后的目录和文件数量；只能证明文件完整、可解压。
- **人工功能测试**：项目负责人真实环境测试、三条授权 Hazel 普通文字测试、UI/安全/模拟回归；只覆盖当时环境与步骤。
- **长期稳定性**：尚未充分完成；180 秒 Mock 短时运行不是长期稳定性测试，也不覆盖大规模账号、真实媒体/卡片、真实重连等场景。

## 8. 问题反馈

本项目**不开设官方群聊**。问题、缺陷和建议请通过 [GitHub Issues](https://github.com/chernobyledk/LvDong-Relink/issues) 提交。

提交时请附：LvDong 版本、Windows 版本、QQ 版本、复现步骤、错误发生环节和脱敏诊断摘要。不要公开真实账号、群号、聊天原文、API Key、Token、密码或未脱敏截图。

[返回 README](README.md) · [中文教程](USER-GUIDE.zh-CN.md) · [已知问题](KNOWN-ISSUES.md) · [安全审查与发行范围](SECURITY-RELEASE-SCOPE.md)
