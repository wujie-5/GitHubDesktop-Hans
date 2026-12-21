using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace GitHubDesktopHans
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var flags = args.Select(a => a.ToLowerInvariant()).ToHashSet();

            if (flags.Contains("--patch") || flags.Contains("--install"))
            {
                var r = Core.Patch(true);
                Core.Log(r.Message);
                Environment.ExitCode = r.Ok ? 0 : 1;
                return;
            }

            if (flags.Contains("--restore") || flags.Contains("--rollback"))
            {
                var r = Core.Restore(true);
                Core.Log(r.Message);
                Environment.ExitCode = r.Ok ? 0 : 1;
                return;
            }

            if (flags.Contains("--status"))
            {
                var st = Core.GetState();
                var text = st.AppDir == null
                    ? "未检测到 GitHub Desktop"
                    : $"版本 {st.Version}｜{(st.IsPatched ? "已汉化" : "原版")}｜自动汉化 {(Core.LoadSettings().Auto ? "开启" : "关闭")}";
                Core.Log("状态查询: " + text);
                Environment.ExitCode = 0;
                return;
            }

            if (flags.Contains("--auto"))
            {
                var on = args.Any(a => string.Equals(a, "on", StringComparison.OrdinalIgnoreCase))
                         || args.Any(a => string.Equals(a, "true", StringComparison.OrdinalIgnoreCase))
                         || args.Any(a => string.Equals(a, "1", StringComparison.Ordinal));
                var settings = Core.LoadSettings();
                settings.Auto = on;
                Core.SaveSettings(settings);
                try { Core.SetAutostart(on); } catch { }
                Core.Log(on ? "已开启自动汉化（开机自启 + 更新后自动重新汉化）" : "已关闭自动汉化");
                Environment.ExitCode = 0;
                return;
            }

            if (flags.Contains("--shortcut"))
            {
                try
                {
                    foreach (var p in Core.CreateShortcuts()) Core.Log("已创建快捷方式: " + p);
                    Environment.ExitCode = 0;
                }
                catch (Exception ex)
                {
                    Core.Log("创建快捷方式失败: " + ex.Message);
                    Environment.ExitCode = 1;
                }
                return;
            }

            if (flags.Contains("--stop"))
            {
                var n = Core.StopOtherInstances();
                Core.Log($"已结束 {n} 个后台实例");
                Environment.ExitCode = 0;
                return;
            }

            if (flags.Contains("--uninstall"))
            {
                Core.Log(Core.Uninstall());
                Environment.ExitCode = 0;
                return;
            }

            if (flags.Contains("--tray"))
            {
                Application.Run(new TrayContext());
                return;
            }

            Application.Run(new MainForm());
        }
    }

    /// <summary>开机自启时只显示托盘图标，不弹主窗口</summary>
    internal sealed class TrayContext : ApplicationContext
    {
        private readonly NotifyIcon tray;
        private readonly AutoWatcher watcher = new AutoWatcher();

        public TrayContext()
        {
            tray = new NotifyIcon { Text = "GitHub Desktop 汉化工具", Visible = true };
            try { tray.Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { tray.Icon = SystemIcons.Application; }

            var menu = new ContextMenuStrip();
            var autoItem = new ToolStripMenuItem("自动汉化") { CheckOnClick = true, Checked = Core.LoadSettings().Auto };
            autoItem.CheckedChanged += (_, __) => SetAuto(autoItem.Checked);

            menu.Items.Add("显示主窗口", null, (_, __) => new MainForm().Show());
            menu.Items.Add("一键汉化", null, (_, __) =>
            {
                var r = Core.Patch(true);
                tray.ShowBalloonTip(2000, "GitHub Desktop 汉化", r.Message, r.Ok ? ToolTipIcon.Info : ToolTipIcon.Error);
            });
            menu.Items.Add("还原原版", null, (_, __) =>
            {
                var r = Core.Restore(true);
                tray.ShowBalloonTip(2000, "GitHub Desktop 汉化", r.Message, r.Ok ? ToolTipIcon.Info : ToolTipIcon.Error);
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(autoItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (_, __) => Exit());
            tray.ContextMenuStrip = menu;

            watcher.Message += msg =>
            {
                Core.Log(msg);
                tray.ShowBalloonTip(2000, "自动汉化", msg, ToolTipIcon.Info);
            };

            var settings = Core.LoadSettings();
            if (settings.Auto)
            {
                watcher.Start();
                autoItem.Checked = true;
            }
        }

        private void SetAuto(bool enabled)
        {
            var s = Core.LoadSettings();
            s.Auto = enabled;
            Core.SaveSettings(s);
            try { Core.SetAutostart(enabled); } catch { }
            if (enabled) watcher.Start(); else watcher.Stop();
        }

        private void Exit()
        {
            watcher.Dispose();
            tray.Visible = false;
            tray.Dispose();
            ExitThread();
        }
    }
}
