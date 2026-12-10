# LvDong Relink

**Independent access. Open connections. Modular by design.**

LvDong Relink is a modular Windows QQNT client-integration and bot ecosystem framework. Hazel owns the native access/session layer, Viridis handles per-account routing, queues, allowlists, AI and external bridges, and Ameki provides the desktop console and diagnostics.

It is an independent third-party project, not affiliated with Tencent. It is not a SnowLuma fork, rebranded branch, thin wrapper or direct port; SnowLuma was an important early technical reference. The project implements client integration and protocol adaptation, not the complete Tencent QQ network protocol.

> **Current release scope:** only the peripheral preview and peripheral source are public. The complete release and Hazel runtime are not yet published. Authorization scope and current status are centralized in [Security and release scope](SECURITY-RELEASE-SCOPE.md). The preview cannot substitute for the complete release.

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

| Capability | Complete local candidate | Peripheral preview | Peripheral source |
| --- | --- | --- | --- |
| Hazel native host | Yes | No | No |
| Normal QQ hosting/messaging | Yes, three authorized text tests | No | No |
| Multi-account UI | Yes | UI/demo | Source |
| QQBridge / AstrBot / OneBot | Adapter entry points | UI/config only | Source |
| AI / Effort / role Markdown | Yes | Config/view only | Source |
| UIA backup mode | Entry point | Entry point | Source |
| Diagnostics/export | Yes | Demo/read-only | Source |
| Public code | Core closed; periphery MIT | Peripheral files | MIT periphery |

## Status

The project is intentionally early-stage. It has basic features, owner-confirmed manual testing, three authorized Hazel native-host text tests and security/mock regressions, but lacks sufficient long-term stability and broad compatibility validation. No guarantee of universal stability, all-version compatibility or account safety is made. See [KNOWN-ISSUES](KNOWN-ISSUES.md).

## Origins and thanks

Special thanks to the **SnowLuma** developers and contributors. Early research studied SnowLuma’s architecture, lifecycle, event conversion, OneBot adaptation and console workflows. The current public package contains no SnowLuma source, binary or runtime dependency. Also thanks to OpenQQ, LuckyLilliaBot, MiaoKo, QQBridge, AstrBot, OneBot, and the UIA research projects; see [ACKNOWLEDGEMENTS](ACKNOWLEDGEMENTS.md) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

## License

Peripheral self-developed code is MIT-licensed. The Hazel core, third-party components, QQ/QQNT trademarks and brand assets are not covered by MIT. QQBridge is not bundled and its upstream license applies. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

[中文 README](README.md) · [中文教程](USER-GUIDE.zh-CN.md) · [Feature comparison](FEATURE-COMPARISON.md)
