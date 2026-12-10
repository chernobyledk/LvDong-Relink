# LvDong Relink Download and Version Guide

Updated: 2026-12-10  
Current stable release: `v1.0`  
Repository: <https://github.com/chernobyledk/LvDong-Relink>

## 1. Choose the right archive

| Archive | Status | Hazel runtime included | Purpose |
| --- | --- | --- | --- |
| `LvDong-Relink-v1.0-Full-win-x64.zip` | **Current stable release** | Yes | Complete product for normal installation and use |
| `LvDong-Relink-v1.0-Peripheral-Preview-win-x64.zip` | Historical peripheral preview (`v1.0-peripheral-preview`) | No | Historical UI, configuration and demo review only; normal QQ hosting is unavailable |
| `LvDong-Relink-v1.0-Peripheral-Source.zip` | Peripheral source | No | Review/build Viridis and Ameki peripheral code; no Hazel core |

The full release and the peripheral preview are not the same product. **Use the Full archive when you need normal QQ account hosting.**  
The peripheral source archive contains no Hazel runtime and is not a runnable product.

## 2. Download links

- Current stable release: <https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0>
- Full ZIP: <https://github.com/chernobyledk/LvDong-Relink/releases/download/v1.0/LvDong-Relink-v1.0-Full-win-x64.zip>
- Peripheral source ZIP: <https://github.com/chernobyledk/LvDong-Relink/releases/download/v1.0/LvDong-Relink-v1.0-Peripheral-Source.zip>
- SHA-256 manifest: <https://github.com/chernobyledk/LvDong-Relink/releases/download/v1.0/SHA256SUMS.txt>
- Historical peripheral preview: <https://github.com/chernobyledk/LvDong-Relink/releases/tag/v1.0-peripheral-preview>

Download only from the GitHub Release or repository links above. QQBridge, AstrBot, Codex, Claude Code, DSH and other external applications must be installed separately from their upstream sources.

## 3. Verify the download

Compute SHA-256 in PowerShell:

```powershell
Get-FileHash .\LvDong-Relink-v1.0-Full-win-x64.zip -Algorithm SHA256
```

Compare the result with the matching entry in `SHA256SUMS.txt`. The current Full ZIP SHA-256 is:

```text
4E973099E66910AF26DFECDE858EA20961D8FCDB33792ECF3A6AF975B4A8725D
```

**File-integrity verification only shows that the archive is intact and extractable. It does not prove that the application runs, that messaging works, or that an account is safe to use.** See [KNOWN-ISSUES](KNOWN-ISSUES.md) for functional and long-term test scope.

## 4. Extract and first launch

1. Extract the Full ZIP into a new writable directory; do not run it from the ZIP preview window.
2. The root should contain:
   - `LvDong Relink.exe`
   - `Hazel/`
   - `Viridis/`
   - `Ameki/`
3. Run `LvDong Relink.exe`.
4. In Settings, select the official `QQ.exe`; in Account Center, refresh or enter an account you are authorized to use.
5. Use a separate test directory and a recoverable test account first. If the same account is already signed in elsewhere, sign out that instance normally before hosting it.
6. Closing the window may minimize it to the tray. Use “Current account settings → Exit” or the tray menu “Exit completely” for a full exit.

See the [Chinese user guide](USER-GUIDE.zh-CN.md) for external bridges, AI, roles, UIA and diagnostics.

## 5. Requirements

- Windows 10/11 x64
- .NET Framework 4.8 (Windows component)
- Official QQNT client, installed and signed in by the user
- Portable Node.js 26.13.0 is bundled in the Full release
- WebView2 SDK/loader is bundled; the embedded third-party console requires the WebView2 Evergreen Runtime
- QQBridge, AstrBot, Codex, Claude Code, DSH and similar tools are installed separately

## 6. License and provenance

- **The Hazel core is a closed-source compiled component.** Only the compiled runtime is published with the Full release; its source, payload-generation material, keys and private research are not public.
- **Viridis and Ameki self-developed peripheral source is released under the MIT license.** MIT does not cover the Hazel core, third-party components, QQ/QQNT trademarks or brand assets.
- QQBridge is not bundled. `v0.2.2-final` uses PolyForm Noncommercial 1.0.0; check upstream terms before commercial use or redistribution.
- See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md) for details.

## 7. Verification boundary

- **File integrity:** SHA-256, ZIP CRC and extracted file counts; proves only that the archive is intact and extractable.
- **Manual functional testing:** owner real-environment checks, three authorized Hazel text tests and UI/security/mock regressions; covers only the recorded environment and steps.
- **Long-term stability:** not sufficiently tested. The 180-second mock run is not a long-term stability test and does not cover large account counts, real media/card matrices or reconnect/recovery.

## 8. Feedback

This project does **not** operate an official chat group. Please use [GitHub Issues](https://github.com/chernobyledk/LvDong-Relink/issues) for problems, defects and suggestions.

Include the LvDong version, Windows version, QQ version, reproduction steps, the failing stage and a redacted diagnostic summary. Never publish real accounts, group IDs, chat contents, API keys, tokens, passwords or unredacted screenshots.

[Back to README](README.en.md) · [Chinese guide](USER-GUIDE.zh-CN.md) · [Known issues](KNOWN-ISSUES.md) · [Security and release scope](SECURITY-RELEASE-SCOPE.md)
