# Third-Party Open-Source Notices

This application uses the following open-source components:

## 1. Fairy-Stockfish-NNUE (Xiangqi Engine)
- **Source**: https://github.com/fairy-stockfish/Fairy-Stockfish-NNUE
- **Upstream Engine**: https://github.com/fairy-stockfish/Fairy-Stockfish
- **Locked Release**: `xiangqi-c07e94a5c7cb` (`fairy-stockfish_x86-64-modern.exe`, SSE4.1+POPCNT, built-in Xiangqi NNUE)
- **SHA-256**: `31CD2E7460E5D19F9514840E92645EBD13D44A9B9A8A773B6B8860584782DFCF`
- **License**: GNU General Public License v3.0 (GPL-3.0)
- **Integration**: Invoked unmodified as an independent child process over standard UCI stdin/stdout pipes. Full source code of Fairy-Stockfish is available at the upstream URLs above.

## 2. Velopack
- **Source**: https://github.com/velopack/velopack
- **License**: MIT License
- **Usage**: Windows installer packaging and automatic update delivery via GitHub Releases.

## 3. .NET 10 Runtime & WPF
- **Source**: https://github.com/dotnet/runtime, https://github.com/dotnet/wpf
- **License**: MIT License
