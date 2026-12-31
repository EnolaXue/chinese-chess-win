# 中国象棋（Windows 轻量单机版）

面向 Windows 11 的轻量级原生中国象棋桌面软件（`.NET 10 LTS + C# WPF`，`win-x64` 自包含发布），无需浏览器、Flash 或额外运行库，内置成熟开源象棋引擎 **Fairy-Stockfish-NNUE**（SSE4.1/POPCNT 版本，兼容低功耗无 AVX 处理器如 Celeron N5095A）。

## 核心功能

- **单机人机对弈**：完整实现中国象棋标准规则（含塞象眼、蹩马腿、炮隔山打牛、过河兵/卒、将帅对面/飞将、将军、绝杀、困毙判负、60回合自然限着及三次重复判和）。
- **三档难度与先后手**：初级、普通、进阶三档棋力，支持选择执红/执黑及红先/黑先（执黑时自动翻转棋盘方便下棋）。
- **悔棋与重开**：支持随时悔棋、重新开始。
- **可靠存档**：自动存档 + 手动命名存档 + 历史棋局加载/删除，完整恢复棋盘、走棋记录、当前行棋方及设置。存档采用独立目录（`%APPDATA%\ChineseChess\Saves`）、版本化 JSON、原子写入与 `.bak` 损坏自动恢复，更新/卸载/重装不丢存档。
- **自动更新**：基于 Velopack + GitHub Releases，启动后异步检查更新，离线不影响游玩，不对局中强制中断。
- **桌面体验**：单实例运行、1080P 及 125%/150% DPI 清晰适配、桌面快捷方式直启。

## 安装方式

前往 [GitHub Releases](https://github.com/EnolaXue/chinese-chess-win/releases) 下载最新版本：

1. **默认安装**：双击 `ChineseChess-win-Setup.exe`，自动安装并在桌面创建快捷方式。
2. **安装到指定目录**（例如 `D:\documents\ChineseChess`）：
   - 将 `ChineseChess-win-Setup.exe` 与 `安装到指定目录.bat` 下载到同一目录，双击运行 `安装到指定目录.bat`；或
   - 在命令行执行：`ChineseChess-win-Setup.exe --installto "D:\documents\ChineseChess"`

## 本地开发与构建

### 环境要求
- Windows 10/11 (x64)
- .NET 10 SDK (`10.0.x`)
- Velopack CLI（仅本地打包需要）：`dotnet tool install -g vpk --version 1.2.161`

### 准备象棋引擎（首次本地开发）
```powershell
New-Item -ItemType Directory -Force -Path engine | Out-Null
Invoke-WebRequest -Uri "https://github.com/fairy-stockfish/Fairy-Stockfish-NNUE/releases/download/xiangqi-c07e94a5c7cb/fairy-stockfish_x86-64-modern.exe" -OutFile "engine/fairy-stockfish-xiangqi.exe" -UseBasicParsing
(Get-FileHash "engine/fairy-stockfish-xiangqi.exe" -Algorithm SHA256).Hash
# 期望值: 31CD2E7460E5D19F9514840E92645EBD13D44A9B9A8A773B6B8860584782DFCF
```

### 构建与测试
```powershell
dotnet build ChineseChess.slnx -c Release
dotnet test ChineseChess.slnx -c Release --no-build --verbosity normal
```

### 发布新版本
推送语义化版本标签（如 `v1.0.1`），GitHub Actions 将自动完成引擎下载校验、测试、自包含发布、Velopack 打包并创建 GitHub Release：
```powershell
git tag v1.0.1
git push origin main --tags
```

## 开源许可与致谢
- 本软件 C# 源码采用 MIT 许可证（见 `LICENSE`）。
- 象棋引擎采用 [Fairy-Stockfish-NNUE](https://github.com/fairy-stockfish/Fairy-Stockfish-NNUE)（GPL-3.0，以独立子进程 UCI 方式调用），详见 `THIRD_PARTY_NOTICES.md`。
- 安装与自动更新基于 [Velopack](https://github.com/velopack/velopack)（MIT）。
