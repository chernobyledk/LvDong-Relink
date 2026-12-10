# 构建与源码说明

公开源码用于构建 **外围预览/外围源码包**，不包含 Hazel 核心源码或运行载荷。完整 Hazel 核心的构建和密钥材料保留在 Ivy 私有研发线，不属于公开构建流程。

## 环境

- Windows x64、PowerShell
- .NET Framework 4.8（64 位系统 C# 编译器）
- Node.js v26.13.0 Windows x64（官方发行件与完整 LICENSE）
- Microsoft WebView2 SDK 1.0.4370.26

[Node.js 官方发行](https://nodejs.org/dist/v26.13.0/) · [WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26)

## 准备运行库

- 将官方 Windows x64 Node.js ZIP 的 `node.exe` 和完整 `LICENSE` 放入同一目录；构建输入的许可证文件名为 `NODE-LICENSE.txt`。
- 将 WebView2 SDK 的 `lib/net462` 下 Core/WinForms DLL，以及 `runtimes/win-x64/native` 的 Loader DLL 放入同一目录。SDK 许可和声明保留在源码。
- 内嵌控制台运行需要 WebView2 Evergreen Runtime；Qt/QQ 客户端等第三方程序需用户另行安装。

## 构建外围预览/源码包

```powershell
& .\Ameki\build\New-DesktopPreview.ps1 `
  -OutputDirectory .\..\desktop-preview `
  -NodeRuntime <Node目录> -WebViewSdk <SDK目录>
```

输出目录包含：

```text
LvDong Relink.exe
Hazel/        # 仅 COMPONENT.md，不含核心运行件
Viridis/
Ameki/
```

## 运行测试

在外围源码根目录运行：

```powershell
node --test .\Viridis\tests\bridge-auth.test.mjs `
  .\Viridis\tests\security-policy.test.mjs `
  .\Viridis\tests\public-brand.test.mjs
```

当前复核结果为 5 项通过。另外可运行桌面桥/格式/多账号历史回归；这些测试使用合成账号、回环服务或 fixture，不等于真实 QQ 送达。

## 完整正式版

完整 Hazel 核心需要私有的启动器、引导 DLL、受保护载荷和历史构建材料。完整正式版按项目所有者确认的桌面正式候选原样打包为 `LvDong-Relink-v1.0-Full-win-x64.zip`，不从公开源码重新构建，也不在公开仓库提供核心源码。公开源码 ZIP 只构建外围包（预览/源码功能），不要用外围构建脚本声称已经构建完整核心。

## 发布核对

- 核对 `SHA256SUMS.txt` 与 ZIP 内容。
- 检查 README、教程、KNOWN、ACK、THIRD-PARTY 的版本一致。
- 不上传私有源码、密钥、真实账号、聊天记录或未脱敏截图。
- 第三方前端（QQBridge、AstrBot 等）按各自上游构建和许可处理。
