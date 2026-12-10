# LvDong Relink

**Independent access. Open connections. Modular by design.**

LvDong Relink is a modular Windows QQNT client-integration and bot ecosystem framework. Hazel owns the native access/session layer, Viridis handles per-account routing, queues, allowlists, AI and external bridges, and Ameki provides the desktop console and diagnostics.

It is an independent third-party project, not affiliated with Tencent. It is not a SnowLuma fork, rebranded branch, thin wrapper or direct port; SnowLuma was an important early technical reference. The project implements client integration and protocol adaptation, not the complete Tencent QQ network protocol.

> **Current release status:** the current stable release is **v1.0**, published as `LvDong-Relink-v1.0-Full-win-x64.zip` and containing the Hazel native-host compiled runtime, Viridis and Ameki. `v1.0-peripheral-preview` is a **historical peripheral preview** without the Hazel runtime and is not a substitute for the complete release. `Peripheral-Source` contains the peripheral source only, without the runtime core. QQBridge itself is not bundled. Hazel is published only as a compiled runtime; its source and payload-generation material remain private. Ivy Relink and the private research archive remain permanently private.

**Quick links:** [Download guide](DOWNLOAD.en.md) · [v1.0 release](https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0) · [Issues](https://github.com/chernobyledk/LvDong-Relink/issues) · [Chinese README](README.md) · [Chinese guide](USER-GUIDE.zh-CN.md) · [Feature comparison](FEATURE-COMPARISON.md) · [Known issues](KNOWN-ISSUES.md)

## Architecture

```text
QQNT client → Hazel native host → Viridis manager(s) → Ameki desktop
                                  ├─ allowlists / queues / dedupe
                                  ├─ QQBridge / AstrBot / OneBot
                                  ├─ AI APIs / DSH / Codex / Claude Code
                                  └─ diagnostics / logs / tasks
```

- **Hazel** — native access and session lifecycle; complete runtime is closed/private.
- **Viridis** — per-account manager, routing, policy, queues, external protocols and AI.
- **Ameki** — WinForms + WebView2 account center, sessions, settings, roles and diagnostics.

## Public scope

| Capability | Current release (v1.0) | Historical peripheral preview | Peripheral source |
| --- | --- | --- | --- |
| Version status | Current stable release | Historical material, retained read-only | Source reference, not a runnable product |
| Hazel native host | Yes | No | No |
| Normal QQ hosting/messaging | Yes, three authorized text tests | No | No |
| Multi-account UI | Yes | UI/demo | Source |
| QQBridge / AstrBot / OneBot | Adapter entry points | UI/config only | Source |
| AI / Effort / role Markdown | Yes | Config/view only | Source |
| UIA backup mode | Entry point | Entry point | Source |
| Diagnostics/export | Yes | Demo/read-only | Source |
| Public code | Hazel closed; Viridis/Ameki periphery MIT | Peripheral files, no Hazel | Viridis/Ameki periphery MIT |
| Public runtime | `LvDong-Relink-v1.0-Full-win-x64.zip` | Historical preview only, no Hazel | None |

## Status

The project is intentionally early-stage. It has basic features, owner-confirmed manual testing, three authorized Hazel native-host text tests and security/mock regressions, but lacks sufficient long-term stability and broad compatibility validation. No guarantee of universal stability, all-version compatibility or account safety is made. See [KNOWN-ISSUES](KNOWN-ISSUES.md).

### Verification boundary

- **File integrity:** SHA-256 and ZIP CRC checks prove that the downloaded archive is intact and extractable; they do not prove that the application runs or that QQ messaging works.
- **Manual functional testing:** the owner's real-environment checks, three authorized Hazel text tests and UI/security/mock regressions cover only the recorded environment and steps.
- **Long-term stability:** not sufficiently tested. The 180-second mock run is not a long-term stability test and does not cover large account counts, real media/card matrices or reconnect/recovery at scale.

## Feedback

This project does **not** operate an official chat group. Please use [GitHub Issues](https://github.com/chernobyledk/LvDong-Relink/issues) for problems, defects and suggestions. Include the version, Windows version, reproduction steps and a redacted diagnostic summary; never post real accounts, group IDs, chat contents, API keys, tokens or unredacted screenshots.

## Download

- Download the current `LvDong-Relink-v1.0-Full-win-x64.zip` from the [v1.0 release](https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0). See the [download guide](DOWNLOAD.en.md) for checks and installation.
- The historical preview remains only at [v1.0-peripheral-preview](https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0-peripheral-preview); it has no Hazel runtime and is not a substitute for v1.0.

## Origins and thanks

Special thanks to the **SnowLuma** developers and contributors. Early research studied SnowLuma’s architecture, lifecycle, event conversion, OneBot adaptation and console workflows. The current public package contains no SnowLuma source, binary or runtime dependency. Also thanks to OpenQQ, LuckyLilliaBot, MiaoKo, QQBridge, AstrBot, OneBot, and the UIA research projects; see [ACKNOWLEDGEMENTS](ACKNOWLEDGEMENTS.md) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

## License

**Viridis and Ameki self-developed peripheral source is released under the MIT license.** Hazel is a closed-source compiled component; the Hazel core, third-party components, QQ/QQNT trademarks and brand assets are not covered by MIT. QQBridge is not bundled and its upstream license applies. Hazel is distributed only as a compiled runtime; its source, payload-generation material and private research remain private. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

[中文 README](README.md) · [中文教程](USER-GUIDE.zh-CN.md) · [Feature comparison](FEATURE-COMPARISON.md)
