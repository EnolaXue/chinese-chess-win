# AGENTS.md — 中国象棋（ChineseChess）协作维护指南

供 Antigravity、Codex、WorkBuddy 共同维护本项目时遵循的最小规则与架构说明。

## 项目概览
- **技术栈**：.NET 10 LTS + C# WPF（`net10.0-windows`），`win-x64` 自包含发布。
- **目标环境**：Windows 11、Intel Celeron N5095A（SSE4.1/4.2/POPCNT，**无 AVX/AVX2/BMI2**）、16GB RAM、核显、1080P（125%/150% DPI 缩放）。
- **仓库**：`https://github.com/EnolaXue/chinese-chess-win`（公开仓库）。

## 目录结构
- `src/ChineseChess.Core/`：纯 .NET 10 核心库（零 WPF 依赖，便于单元测试）
  - `Models/`：棋子、坐标、走法、难度、对局状态模型
  - `Rules/`：`XiangqiBoard`（规则与 FEN/UCI）、`ChineseNotationFormatter`（中文记谱）、`GameSession`（对局状态机与悔棋）
  - `Engine/`：`EngineConfig`（锁定引擎版本与 SHA-256）、`WindowsJobObject`（防残留子进程）、`FairyStockfishEngine`（异步 UCI 适配）
  - `Persistence/`：`GameSaveService`（`%APPDATA%\ChineseChess\Saves` 原子写入 + `.bak` 自动恢复）
- `src/ChineseChess.App/`：WPF 桌面应用
  - `Program.cs`：Velopack 启动钩子 + `SingleInstanceService` 单实例互斥
  - `Controls/XiangqiBoardControl.cs`：纯 2D 矢量绘制传统浅木色棋盘与棋子（DPI 无损）
  - `MainWindow.xaml(.cs)` & `Dialogs/`：主界面、保存/加载弹窗
  - `Services/UpdateService.cs`：Velopack + GitHub Releases 非阻塞自动更新
- `tests/ChineseChess.Tests/`：xUnit 自动化测试（规则、真实引擎对局/悔棋/退出、存档与损坏恢复）
- `.github/workflows/release.yml`：CI 构建测试 + `v*` 标签自动发布 Velopack 安装包

## 关键约束（维护必守）
1. **隐私红线**：严禁向公开仓库提交任何硬件调研报告、个人信息、棋局存档、凭据或参考截图（`.gitignore` 已屏蔽 `docs/硬件调研报告.md` 及常见图片/存档后缀，提交前仍需复核 `git status`）。
2. **引擎约束**：必须使用无 AVX/AVX2 依赖的 `fairy-stockfish_x86-64-modern.exe`（锁定版本与 SHA-256 见 `EngineConfig.cs`）；保持 `Threads <= 2`、`Hash <= 32MB` 及有限思考时间，避免低功耗 CPU 卡顿；保持 `WindowsJobObject` 确保无残留进程。
3. **存档兼容**：存档位于 `%APPDATA%\ChineseChess\Saves`，不得迁移到安装目录；变更 JSON 结构时递增 `SchemaVersion` 并保持向后兼容。
4. **Windows `.bat` 换行**：`scripts/安装到指定目录.bat` 必须保持 CRLF (`\r\n`)。

## 常用命令
- 构建：`dotnet build ChineseChess.slnx -c Release`
- 测试：`dotnet test ChineseChess.slnx -c Release --verbosity normal`
- 本地打包（需已安装 `vpk`）：
  ```powershell
  dotnet publish src/ChineseChess.App/ChineseChess.App.csproj -c Release -r win-x64 --self-contained true -p:Version=1.0.0 -o publish
  vpk pack --packId ChineseChess --packVersion 1.0.0 --packDir publish --mainExe ChineseChess.exe --packTitle "中国象棋" --runtime win-x64 --icon src/ChineseChess.App/Assets/app.ico --shortcuts Desktop,StartMenuRoot --outputDir Releases
  ```
- 正式发版：在 `main` 分支提交后打 tag（`git tag vX.Y.Z`）并推送（`git push origin main --tags`），由 GitHub Actions 自动构建发布。
