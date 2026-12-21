using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GitHubDesktopHans
{
    public sealed class PatchResult
    {
        public bool Ok;
        public string Message;
        public string Version;
        public string AppDir;
        public int HitRules;
        public int Replacements;
    }

    public sealed class AppState
    {
        public string AppDir;
        public string Version;
        public bool HasBackup;
        public bool IsPristine;   // 当前文件 == 原版
        public bool IsPatched;    // 当前文件 == 已汉化（与备份不同且存在安装记录）
        public bool Running;
    }

    public static class Core
    {
        public const string ToolName = "GitHub Desktop 汉化工具";
        public const string ToolVersion = "1.0.0";

        public static string GithubRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitHubDesktop");

        public static string DataRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitHubDesktopHans");

        public static string BackupRoot => Path.Combine(DataRoot, "backup");
        public static string LogFile => Path.Combine(DataRoot, "hans.log");
        public static string SettingsFile => Path.Combine(DataRoot, "settings.json");
        public static string StateFile => Path.Combine(DataRoot, "state.json");

        public static readonly string[] Files = { "main.js", "renderer.js" };

        // ---------- 工具函数 ----------

        public static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(DataRoot);
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
                File.AppendAllText(LogFile, line + Environment.NewLine, new UTF8Encoding(false));
                if (new FileInfo(LogFile).Length > 1024 * 512)
                {
                    var old = LogFile + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(LogFile, old);
                }
            }
            catch { /* 日志失败不影响主流程 */ }
        }

        public static string Sha256(string path)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
        }

        public static bool IsAppRunning() => Process.GetProcessesByName("GitHubDesktop").Length > 0;

        public static bool TryCloseApp(TimeSpan wait)
        {
            var procs = Process.GetProcessesByName("GitHubDesktop");
            if (procs.Length == 0) return true;
            foreach (var p in procs)
            {
                try { p.CloseMainWindow(); } catch { }
            }
            var deadline = DateTime.UtcNow + wait;
            while (DateTime.UtcNow < deadline)
            {
                if (Process.GetProcessesByName("GitHubDesktop").Length == 0) return true;
                System.Threading.Thread.Sleep(300);
            }
            foreach (var p in Process.GetProcessesByName("GitHubDesktop"))
            {
                try { p.Kill(true); } catch { }
            }
            System.Threading.Thread.Sleep(500);
            return Process.GetProcessesByName("GitHubDesktop").Length == 0;
        }

        // ---------- 目录发现 ----------

        private static readonly string[] VersionSuffixes = { "beta", "dev", "production" };

        private static IEnumerable<int> VersionKey(string v)
        {
            foreach (var part in v.Split(new[] { '.', '-' }, StringSplitOptions.RemoveEmptyEntries))
                yield return int.TryParse(part, out var n) ? n + 1000 : 0;
        }

        public static List<(string dir, string ver)> DiscoverAppDirs()
        {
            var result = new List<(string, string)>();
            if (!Directory.Exists(GithubRoot)) return result;
            foreach (var d in Directory.GetDirectories(GithubRoot, "app-*"))
            {
                var appDir = Path.Combine(d, "resources", "app");
                if (!File.Exists(Path.Combine(appDir, "main.js"))) continue;
                if (!File.Exists(Path.Combine(appDir, "package.json"))) continue;
                result.Add((appDir, Path.GetFileName(d).Substring("app-".Length)));
            }
            return result
                .OrderByDescending(x => VersionKey(x.Item2).Aggregate(0L, (a, b) => a * 100000 + b))
                .ToList();
        }

        public static string AppVersion(string appDir)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(appDir, "package.json")));
                return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : "unknown";
            }
            catch { return "unknown"; }
        }

        // ---------- 纯净备份 ----------

        public static string BackupDir(string version) => Path.Combine(BackupRoot, version);
        public static bool HasBackup(string version) => File.Exists(Path.Combine(BackupDir(version), "manifest.json"));

        public static string EnsurePristine(string appDir)
        {
            var version = AppVersion(appDir);
            var dir = BackupDir(version);
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (File.Exists(manifestPath)) return dir;

            Directory.CreateDirectory(dir);
            var files = new Dictionary<string, object>();
            foreach (var f in Files)
            {
                var src = Path.Combine(appDir, f);
                var dst = Path.Combine(dir, f);
                File.Copy(src, dst, true);
                files[f] = new { size = new FileInfo(src).Length, sha256 = Sha256(src) };
            }
            var manifest = new { appVersion = version, appDir, createdAt = DateTime.Now.ToString("o"), files };
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            Log($"已建立纯净备份: {dir}");
            return dir;
        }

        public static bool IsPristineDir(string appDir)
        {
            var version = AppVersion(appDir);
            if (!HasBackup(version)) return true;
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(BackupDir(version), "manifest.json")));
            var filesEl = doc.RootElement.GetProperty("files");
            foreach (var f in Files)
            {
                var p = Path.Combine(appDir, f);
                if (!File.Exists(p)) return false;
                var expected = filesEl.GetProperty(f).GetProperty("sha256").GetString();
                if (!string.Equals(Sha256(p), expected, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        public static void RestorePristine(string appDir)
        {
            var dir = BackupDir(AppVersion(appDir));
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath)) throw new InvalidOperationException("没有纯净备份，无法还原");
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var filesEl = doc.RootElement.GetProperty("files");
            foreach (var f in Files)
            {
                File.Copy(Path.Combine(dir, f), Path.Combine(appDir, f), true);
                var expected = filesEl.GetProperty(f).GetProperty("sha256").GetString();
                if (!string.Equals(Sha256(Path.Combine(appDir, f)), expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"还原后校验不一致: {f}");
            }
            Log("已从纯净备份还原原版文件");
        }

        /// <summary>清理已经不存在的旧版本备份</summary>
        public static int PruneBackups()
        {
            if (!Directory.Exists(BackupRoot)) return 0;
            var installed = DiscoverAppDirs().Select(x => x.ver).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int removed = 0;
            foreach (var d in Directory.GetDirectories(BackupRoot))
            {
                var ver = Path.GetFileName(d);
                if (installed.Contains(ver)) continue;
                try { Directory.Delete(d, true); removed++; } catch { }
            }
            return removed;
        }

        // ---------- 汉化 / 还原 ----------

        public static AppState GetState()
        {
            var dirs = DiscoverAppDirs();
            var state = new AppState { Running = IsAppRunning() };
            if (dirs.Count == 0) return state;
            state.AppDir = dirs[0].dir;
            state.Version = AppVersion(state.AppDir);
            state.HasBackup = HasBackup(state.Version);
            state.IsPristine = IsPristineDir(state.AppDir);
            state.IsPatched = !state.IsPristine;
            return state;
        }

        private static bool NodeAvailable()
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("node", "--version")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
                p.WaitForExit(5000);
                return p.ExitCode == 0;
            }
            catch { return false; }
        }

        private static bool NodeCheck(params string[] files)
        {
            if (!NodeAvailable()) return true; // 没有 node 就跳过（不是硬依赖）
            foreach (var f in files)
            {
                using var p = Process.Start(new ProcessStartInfo("node", $"--check \"{f}\"")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
                if (!p.WaitForExit(30000) || p.ExitCode != 0)
                {
                    Log($"node --check 失败: {f} {p.StandardError.ReadToEnd()}");
                    return false;
                }
            }
            return true;
        }

        public static PatchResult Patch(bool closeApp = true)
        {
            var result = new PatchResult();
            var dirs = DiscoverAppDirs();
            if (dirs.Count == 0)
            {
                result.Message = "未找到 GitHub Desktop 安装目录（%LOCALAPPDATA%\\GitHubDesktop\\app-*）";
                return result;
            }

            var appDir = dirs[0].dir;
            var version = AppVersion(appDir);
            result.AppDir = appDir;
            result.Version = version;

            if (IsAppRunning())
            {
                if (!closeApp) { result.Message = "GitHub Desktop 正在运行，请先退出应用后重试"; return result; }
                if (!TryCloseApp(TimeSpan.FromSeconds(8)))
                {
                    result.Message = "无法自动关闭 GitHub Desktop，请手动退出后重试";
                    return result;
                }
            }

            var rules = RuleSet.Load();
            EnsurePristine(appDir);
            RestorePristine(appDir);

            try
            {
                int hit = 0, repl = 0;
                foreach (var file in Files)
                {
                    var path = Path.Combine(appDir, file);
                    var original = File.ReadAllText(path, Encoding.UTF8);
                    var normalized = RulesEngine.NormalizeTypographic(original);
                    var sections = file == "main.js"
                        ? rules.Main.Concat(rules.MainDev)
                        : rules.Renderer.Concat(rules.RendererDev);
                    RulesEngine.Apply(normalized, sections, out var patched, out var h, out var r);
                    hit += h; repl += r;

                    // 防御：体积异常缩小说明规则破坏了文件
                    if (patched.Length < normalized.Length * 0.6)
                        throw new InvalidOperationException($"{file} 替换后体积异常（{normalized.Length} → {patched.Length}），已中止");
                    File.WriteAllText(path, patched, new UTF8Encoding(false));
                }

                if (!NodeCheck(Files.Select(f => Path.Combine(appDir, f)).ToArray()))
                    throw new InvalidOperationException("语法校验失败");

                result.Ok = true;
                result.HitRules = hit;
                result.Replacements = repl;
                result.Message = $"汉化完成：版本 {version}，命中规则 {hit} 条，替换 {repl} 处";
                SaveState(appDir, version);
                Log(result.Message);
            }
            catch (Exception ex)
            {
                try { RestorePristine(appDir); } catch { }
                result.Ok = false;
                result.Message = $"汉化失败：{ex.Message}（已自动还原为原版）";
                Log(result.Message);
            }
            return result;
        }

        public static PatchResult Restore(bool closeApp = true)
        {
            var result = new PatchResult();
            var dirs = DiscoverAppDirs();
            if (dirs.Count == 0) { result.Message = "未找到 GitHub Desktop 安装目录"; return result; }
            var appDir = dirs[0].dir;
            result.AppDir = appDir;
            result.Version = AppVersion(appDir);

            if (IsAppRunning())
            {
                if (!closeApp) { result.Message = "GitHub Desktop 正在运行，请先退出应用"; return result; }
                if (!TryCloseApp(TimeSpan.FromSeconds(8))) { result.Message = "无法自动关闭应用，请手动退出后重试"; return result; }
            }

            try
            {
                if (!HasBackup(result.Version))
                {
                    result.Message = "没有该版本的纯净备份（当前就是原版，无需还原）";
                    return result;
                }
                RestorePristine(appDir);
                result.Ok = true;
                result.Message = $"已还原为原版：版本 {result.Version}";
                Log(result.Message);
            }
            catch (Exception ex)
            {
                result.Message = $"还原失败：{ex.Message}";
                Log(result.Message);
            }
            return result;
        }

        private static void SaveState(string appDir, string version)
        {
            var state = new
            {
                installedAt = DateTime.Now.ToString("o"),
                appDir,
                appVersion = version,
                files = Files.ToDictionary(f => f, f => Sha256(Path.Combine(appDir, f)))
            };
            Directory.CreateDirectory(DataRoot);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        }

        // ---------- 自动汉化设置 ----------

        public sealed class Settings
        {
            public bool Auto { get; set; }
        }

        public static Settings LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsFile))
                    return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile)) ?? new Settings();
            }
            catch { }
            return new Settings();
        }

        public static void SaveSettings(Settings s)
        {
            Directory.CreateDirectory(DataRoot);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        }

        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunValue = "GitHubDesktopHans";

        public static void SetAutostart(bool enabled)
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key == null) return;
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (exe != null) key.SetValue(RunValue, $"\"{exe}\" --tray");
            }
            else if (key.GetValue(RunValue) != null)
            {
                key.DeleteValue(RunValue, false);
            }
        }

        public static bool IsAutostartEnabled()
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, false);
            return key?.GetValue(RunValue) != null;
        }

        // ---------- 快捷方式 / 进程 / 卸载 ----------

        private static void CreateShortcut(string linkPath, string target, string arguments)
        {
            var dir = Path.GetDirectoryName(linkPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("无法创建快捷方式（WScript.Shell 不可用）");
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic link = shell.CreateShortcut(linkPath);
            link.TargetPath = target;
            link.Arguments = arguments ?? "";
            link.WorkingDirectory = Path.GetDirectoryName(target) ?? "";
            link.IconLocation = target + ",0";
            link.Description = "GitHub Desktop 汉化工具";
            link.Save();
        }

        /// <summary>创建桌面与开始菜单快捷方式，返回创建的路径列表</summary>
        public static List<string> CreateShortcuts()
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) throw new InvalidOperationException("无法定位当前程序路径");
            var created = new List<string>();

            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "GitHub Desktop 汉化工具.lnk");
            CreateShortcut(desktop, exe, "");
            created.Add(desktop);

            var startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "GitHub Desktop 汉化工具", "GitHub Desktop 汉化工具.lnk");
            CreateShortcut(startMenu, exe, "");
            created.Add(startMenu);
            return created;
        }

        /// <summary>结束其它正在运行的本工具实例（保留当前进程）</summary>
        public static int StopOtherInstances()
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return 0;
            int stopped = 0;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == Environment.ProcessId) continue;
                    if (!string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    p.Kill(true);
                    stopped++;
                }
                catch { }
            }
            return stopped;
        }

        /// <summary>卸载：关闭自动汉化、还原原版、清理开机自启</summary>
        public static string Uninstall()
        {
            var settings = LoadSettings();
            settings.Auto = false;
            SaveSettings(settings);
            SetAutostart(false);
            var r = Restore(true);
            return "已关闭自动汉化与开机自启。" + r.Message;
        }
    }
}
