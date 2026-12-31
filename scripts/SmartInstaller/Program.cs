using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("中国象棋 安装与升级程序")]
[assembly: AssemblyProduct("中国象棋")]
[assembly: AssemblyCompany("Personal")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: AssemblyFileVersion("1.0.1.0")]

namespace ChineseChess.SmartInstaller
{
    internal static class Program
    {
        private const string Magic = "CCSETUP2"; // 8 bytes ASCII
        private const int FooterSize = 40;       // 8 magic + 8 setupOffset + 8 setupLen + 8 nupkgOffset + 8 nupkgLen
        private const string AppId = "ChineseChess";

        [STAThread]
        private static int Main(string[] args)
        {
            bool silent = false;
            bool hasExplicitInstallTo = false;
            bool noRestart = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--silent", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(args[i], "-s", StringComparison.OrdinalIgnoreCase))
                {
                    silent = true;
                }
                else if (string.Equals(args[i], "--norestart", StringComparison.OrdinalIgnoreCase))
                {
                    noRestart = true;
                }
                else if (string.Equals(args[i], "--installto", StringComparison.OrdinalIgnoreCase) ||
                         args[i].StartsWith("--installto=", StringComparison.OrdinalIgnoreCase))
                {
                    hasExplicitInstallTo = true;
                }
            }

            string existingInstallDir = hasExplicitInstallTo ? null : FindExistingInstallDirectory();
            string tempDir = Path.Combine(Path.GetTempPath(), "ChineseChess_Setup_" + Guid.NewGuid().ToString("N"));

            try
            {
                FooterInfo footer;
                if (!ReadFooter(out footer))
                {
                    ShowError("安装包数据不完整，无法继续安装。\n请重新下载完整的安装包后重试。", silent);
                    return 2;
                }

                // Case 1: Existing installation detected -> atomic in-place upgrade via Update.exe apply
                if (!string.IsNullOrEmpty(existingInstallDir))
                {
                    if (!EnsureAppClosed(silent, existingInstallDir))
                        return 0;

                    Directory.CreateDirectory(tempDir);
                    string nupkgPath = Path.Combine(tempDir, "ChineseChess-1.0.1-full.nupkg");
                    if (!ExtractSlice(footer.NupkgOffset, footer.NupkgLength, nupkgPath))
                    {
                        ShowError("升级包提取失败，请重新下载安装包后重试。", silent);
                        return 2;
                    }

                    string updateExe = Path.Combine(existingInstallDir, "Update.exe");
                    var applyArgs = new List<string>();
                    applyArgs.Add("apply");
                    if (silent)
                        applyArgs.Add("--silent");
                    applyArgs.Add("--package");
                    applyArgs.Add(QuoteArg(nupkgPath));
                    if (silent || noRestart)
                        applyArgs.Add("--norestart");
                    else
                        applyArgs.Add("--restart");

                    var psi = new ProcessStartInfo
                    {
                        FileName = updateExe,
                        Arguments = string.Join(" ", applyArgs.ToArray()),
                        UseShellExecute = false,
                        WorkingDirectory = tempDir,
                        CreateNoWindow = silent
                    };

                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                        {
                            ShowError("无法启动原地升级程序（Update.exe）。", silent);
                            return 3;
                        }
                        proc.WaitForExit();
                        if (proc.ExitCode != 0)
                        {
                            ShowError("原地升级失败（退出码 " + proc.ExitCode + "）。\n您的原有程序与棋局存档不受影响。", silent);
                        }
                        return proc.ExitCode;
                    }
                }

                // Case 2: Fresh install (or explicit --installto) -> run embedded Velopack Setup.exe
                Directory.CreateDirectory(tempDir);
                string innerSetupPath = Path.Combine(tempDir, "ChineseChess-win-Setup.exe");
                if (!ExtractSlice(footer.SetupOffset, footer.SetupLength, innerSetupPath))
                {
                    ShowError("安装包提取失败，请重新下载完整的安装包后重试。", silent);
                    return 2;
                }

                var freshArgs = new List<string>();
                for (int i = 0; i < args.Length; i++)
                {
                    freshArgs.Add(QuoteArg(args[i]));
                }

                var freshPsi = new ProcessStartInfo
                {
                    FileName = innerSetupPath,
                    Arguments = string.Join(" ", freshArgs.ToArray()),
                    UseShellExecute = false,
                    WorkingDirectory = tempDir
                };

                using (var proc = Process.Start(freshPsi))
                {
                    if (proc == null)
                    {
                        ShowError("无法启动安装程序。", silent);
                        return 3;
                    }
                    proc.WaitForExit();
                    return proc.ExitCode;
                }
            }
            catch (Exception ex)
            {
                ShowError("安装或升级过程中发生错误：\n\n" + ex.Message, silent);
                return 1;
            }
            finally
            {
                TryDeleteDirectory(tempDir);
            }
        }

        private struct FooterInfo
        {
            public long SetupOffset;
            public long SetupLength;
            public long NupkgOffset;
            public long NupkgLength;
        }

        private static string QuoteArg(string arg)
        {
            if (string.IsNullOrEmpty(arg))
                return "\"\"";
            if (arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                return arg;
            return "\"" + arg.Replace("\"", "\\\"") + "\"";
        }

        private static bool EnsureAppClosed(bool silent, string installDir)
        {
            Process[] running = Process.GetProcessesByName(AppId);
            if (running.Length == 0)
                return true;

            if (!silent)
            {
                DialogResult res = MessageBox.Show(
                    "检测到“中国象棋”正在运行。\n\n将自动关闭当前游戏并原地升级至最新版本：\n" + installDir + "\n\n您的棋局存档、设置和桌面快捷方式都会完整保留。\n是否立即继续？",
                    "中国象棋 - 原地升级",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (res != DialogResult.Yes)
                {
                    DisposeAll(running);
                    return false;
                }
            }

            foreach (Process p in running)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(5000))
                        {
                            p.Kill();
                            p.WaitForExit(3000);
                        }
                    }
                }
                catch { }
            }

            DisposeAll(running);

            // Also ensure no stray engine child process from this install holds file handles
            Process[] engines = Process.GetProcessesByName("fairy-stockfish-xiangqi");
            foreach (Process ep in engines)
            {
                try
                {
                    ProcessModule mod = ep.MainModule;
                    if (mod != null && mod.FileName != null &&
                        mod.FileName.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                    {
                        ep.Kill();
                        ep.WaitForExit(3000);
                    }
                }
                catch { }
            }
            DisposeAll(engines);

            // Brief pause so Windows releases file handles after process exit
            System.Threading.Thread.Sleep(400);
            return true;
        }

        private static void DisposeAll(Process[] processes)
        {
            foreach (Process p in processes)
            {
                try { p.Dispose(); } catch { }
            }
        }

        private static string FindExistingInstallDirectory()
        {
            // 1. HKCU Uninstall key (standard Velopack per-user install location)
            string dir = ReadInstallDirFromRegistry(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId);
            if (dir != null) return dir;

            // 2. HKLM Uninstall keys (in case installed per-machine or 32-bit view)
            dir = ReadInstallDirFromRegistry(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId);
            if (dir != null) return dir;

            dir = ReadInstallDirFromRegistry(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId);
            if (dir != null) return dir;

            // 3. Desktop shortcut fallback (中国象棋.lnk)
            try
            {
                string desktopLnk = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    "中国象棋.lnk");
                if (File.Exists(desktopLnk))
                {
                    string target = ResolveShortcutTarget(desktopLnk);
                    dir = DeriveRootFromExePath(target);
                    if (dir != null) return dir;
                }
            }
            catch { }

            // 4. Default Velopack per-user install directory
            string defaultDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppId);
            if (IsValidVelopackInstall(defaultDir))
                return defaultDir;

            return null;
        }

        private static string ReadInstallDirFromRegistry(RegistryKey root, string subKeyPath)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(subKeyPath))
                {
                    if (key == null) return null;

                    string installLoc = key.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrWhiteSpace(installLoc))
                    {
                        string trimmed = installLoc.Trim().Trim('"');
                        if (IsValidVelopackInstall(trimmed))
                            return trimmed;
                    }

                    string uninstallStr = key.GetValue("UninstallString") as string;
                    if (!string.IsNullOrWhiteSpace(uninstallStr))
                    {
                        string exePath = ExtractFirstPath(uninstallStr);
                        if (!string.IsNullOrEmpty(exePath))
                        {
                            string parent = Path.GetDirectoryName(exePath);
                            if (parent != null && IsValidVelopackInstall(parent))
                                return parent;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string ExtractFirstPath(string commandLine)
        {
            string s = commandLine.Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1)
                    return s.Substring(1, end - 1);
            }
            int space = s.IndexOf(' ');
            return space > 0 ? s.Substring(0, space) : s;
        }

        private static string DeriveRootFromExePath(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
                return null;

            string dir = Path.GetDirectoryName(exePath);
            if (dir == null)
                return null;

            if (IsValidVelopackInstall(dir))
                return dir;

            string parent = Path.GetDirectoryName(dir);
            if (parent != null && IsValidVelopackInstall(parent))
                return parent;

            return null;
        }

        private static bool IsValidVelopackInstall(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return false;
            return File.Exists(Path.Combine(dir, "Update.exe"));
        }

        private static string ResolveShortcutTarget(string lnkPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return null;
            object shell = Activator.CreateInstance(shellType);
            if (shell == null) return null;

            try
            {
                object shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { lnkPath });
                if (shortcut == null) return null;

                object target = shortcut.GetType().InvokeMember(
                    "TargetPath",
                    BindingFlags.GetProperty,
                    null,
                    shortcut,
                    null);
                return target as string;
            }
            finally
            {
                if (Marshal.IsComObject(shell))
                    Marshal.ReleaseComObject(shell);
            }
        }

        private static string GetSelfPath()
        {
            ProcessModule module = Process.GetCurrentProcess().MainModule;
            return module != null ? module.FileName : Assembly.GetExecutingAssembly().Location;
        }

        private static bool ReadFooter(out FooterInfo info)
        {
            info = new FooterInfo();
            using (var fs = new FileStream(GetSelfPath(), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length < FooterSize)
                    return false;

                fs.Seek(-FooterSize, SeekOrigin.End);
                byte[] footer = new byte[FooterSize];
                if (ReadExact(fs, footer, FooterSize) != FooterSize)
                    return false;

                string magic = Encoding.ASCII.GetString(footer, 0, 8);
                if (!string.Equals(magic, Magic, StringComparison.Ordinal))
                    return false;

                info.SetupOffset = BitConverter.ToInt64(footer, 8);
                info.SetupLength = BitConverter.ToInt64(footer, 16);
                info.NupkgOffset = BitConverter.ToInt64(footer, 24);
                info.NupkgLength = BitConverter.ToInt64(footer, 32);

                if (info.SetupOffset <= 0 || info.SetupLength <= 0 || info.SetupOffset + info.SetupLength + FooterSize > fs.Length)
                    return false;
                if (info.NupkgOffset <= 0 || info.NupkgLength <= 0 || info.NupkgOffset + info.NupkgLength + FooterSize > fs.Length)
                    return false;

                return true;
            }
        }

        private static bool ExtractSlice(long offset, long length, string destinationPath)
        {
            using (var fs = new FileStream(GetSelfPath(), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (offset < 0 || length <= 0 || offset + length > fs.Length)
                    return false;

                fs.Seek(offset, SeekOrigin.Begin);
                using (var outFs = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[65536];
                    long remaining = length;
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = fs.Read(buffer, 0, toRead);
                        if (read <= 0)
                            return false;
                        outFs.Write(buffer, 0, read);
                        remaining -= read;
                    }
                    outFs.Flush();
                }

                return true;
            }
        }

        private static int ReadExact(Stream stream, byte[] buffer, int count)
        {
            int total = 0;
            while (total < count)
            {
                int r = stream.Read(buffer, total, count - total);
                if (r <= 0) break;
                total += r;
            }
            return total;
        }

        private static void ShowError(string message, bool silent)
        {
            if (!silent)
            {
                MessageBox.Show(message, "中国象棋 - 安装提示", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch { }
        }
    }
}
