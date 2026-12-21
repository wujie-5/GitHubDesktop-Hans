using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GitHubDesktopHans
{
    public sealed class MainForm : Form
    {
        private readonly Label lblTitle = new Label();
        private readonly Label lblStatus = new Label();
        private readonly Button btnPatch = new Button();
        private readonly Button btnRestore = new Button();
        private readonly Button btnAuto = new Button();
        private readonly Button btnRefresh = new Button();
        private readonly TextBox txtLog = new TextBox();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly AutoWatcher watcher = new AutoWatcher();
        private bool exiting;

        public MainForm(bool startHidden = false)
        {
            BuildUi();
            BuildTray();
            watcher.Message += AppendLog;

            var settings = Core.LoadSettings();
            if (settings.Auto)
            {
                watcher.Start();
                btnAuto.Text = "关闭自动汉化";
            }

            Load += (_, __) =>
            {
                if (startHidden) { Hide(); WindowState = FormWindowState.Minimized; ShowInTaskbar = false; }
                RefreshStatus();
                if (settings.Auto) AppendLog("自动汉化守护已在后台运行");
            };
            RefreshStatus();
        }

        private void BuildUi()
        {
            Text = "GitHub Desktop 汉化工具";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(660, 520);
            MinimumSize = new Size(620, 480);
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.FromArgb(246, 248, 250);
            try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { }

            lblTitle.Text = "GitHub Desktop 汉化工具";
            lblTitle.Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(20, 18);

            lblStatus.Text = "正在检测…";
            lblStatus.Location = new Point(22, 62);
            lblStatus.Size = new Size(616, 56);
            lblStatus.Font = new Font("Microsoft YaHei UI", 9.5f);

            btnPatch.Text = "一键汉化";
            btnPatch.Size = new Size(120, 36);
            btnPatch.Location = new Point(22, 126);
            btnPatch.BackColor = Color.FromArgb(31, 111, 235);
            btnPatch.ForeColor = Color.White;
            btnPatch.FlatStyle = FlatStyle.Flat;
            btnPatch.Click += async (_, __) => await RunAsync(() => Core.Patch(true));

            btnRestore.Text = "还原原版";
            btnRestore.Size = new Size(120, 36);
            btnRestore.Location = new Point(152, 126);
            btnRestore.Click += async (_, __) => await RunAsync(() => Core.Restore(true));

            btnAuto.Size = new Size(150, 36);
            btnAuto.Location = new Point(282, 126);
            btnAuto.Click += (_, __) => ToggleAuto();

            btnRefresh.Text = "刷新状态";
            btnRefresh.Size = new Size(100, 36);
            btnRefresh.Location = new Point(442, 126);
            btnRefresh.Click += (_, __) => RefreshStatus();

            var btnLog = new Button { Text = "打开日志", Size = new Size(100, 36), Location = new Point(552, 126) };
            btnLog.Click += (_, __) =>
            {
                try
                {
                    Directory.CreateDirectory(Core.DataRoot);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Core.DataRoot}\"") { UseShellExecute = true });
                }
                catch (Exception ex) { AppendLog("打开日志目录失败：" + ex.Message); }
            };

            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.Location = new Point(22, 178);
            txtLog.Size = new Size(616, 316);
            txtLog.BackColor = Color.FromArgb(255, 255, 255);
            txtLog.Font = new Font("Consolas", 9f);

            Controls.AddRange(new Control[] { lblTitle, lblStatus, btnPatch, btnRestore, btnAuto, btnRefresh, btnLog, txtLog });

            FormClosing += (s, e) =>
            {
                if (!exiting && watcher.Enabled)
                {
                    e.Cancel = true;
                    Hide();
                    ShowInTaskbar = false;
                    tray.ShowBalloonTip(1500, "仍在后台运行", "自动汉化已开启，双击托盘图标可重新打开窗口。", ToolTipIcon.Info);
                }
            };
        }

        private void BuildTray()
        {
            tray.Text = "GitHub Desktop 汉化工具";
            try { tray.Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { tray.Icon = SystemIcons.Application; }
            var menu = new ContextMenuStrip();
            menu.Items.Add("显示主窗口", null, (_, __) => { Show(); WindowState = FormWindowState.Normal; ShowInTaskbar = true; Activate(); });
            menu.Items.Add("一键汉化", null, async (_, __) => await RunAsync(() => Core.Patch(true)));
            menu.Items.Add("还原原版", null, async (_, __) => await RunAsync(() => Core.Restore(true)));
            menu.Items.Add(new ToolStripSeparator());
            var autoItem = new ToolStripMenuItem("自动汉化") { CheckOnClick = true, Checked = Core.LoadSettings().Auto };
            autoItem.CheckedChanged += (_, __) => SetAuto(autoItem.Checked);
            menu.Items.Add(autoItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (_, __) => { exiting = true; tray.Visible = false; watcher.Dispose(); Close(); Application.Exit(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (_, __) => { Show(); WindowState = FormWindowState.Normal; ShowInTaskbar = true; Activate(); };
            tray.Visible = true;
        }

        private void ToggleAuto() => SetAuto(!watcher.Enabled);

        private void SetAuto(bool enabled)
        {
            var s = Core.LoadSettings();
            s.Auto = enabled;
            Core.SaveSettings(s);
            try { Core.SetAutostart(enabled); } catch (Exception ex) { AppendLog("写入开机自启失败：" + ex.Message); }

            if (enabled)
            {
                watcher.Start();
                btnAuto.Text = "关闭自动汉化";
                AppendLog("已开启自动汉化：开机自动运行，应用更新后自动重新汉化");
            }
            else
            {
                watcher.Stop();
                btnAuto.Text = "开启自动汉化";
                AppendLog("已关闭自动汉化");
            }
            RefreshStatus();
        }

        private async Task RunAsync(Func<PatchResult> action)
        {
            SetBusy(true);
            try
            {
                var result = await Task.Run(action);
                AppendLog(result.Message);
                if (result.Ok) RefreshStatus();
            }
            catch (Exception ex)
            {
                AppendLog("操作异常：" + ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            btnPatch.Enabled = btnRestore.Enabled = btnRefresh.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void RefreshStatus()
        {
            try
            {
                var st = Core.GetState();
                if (st.AppDir == null)
                {
                    lblStatus.Text = "未检测到 GitHub Desktop：请先安装官方客户端。\r\n本工具支持 Windows 版 GitHub Desktop（app-* 解包结构）。";
                }
                else
                {
                    var stateText = st.IsPatched ? "已汉化 ✔" : (st.HasBackup ? "原版（可汉化）" : "原版");
                    if (st.Running) stateText += "  ·  应用正在运行";
                    lblStatus.Text = $"应用版本：{st.Version}    状态：{stateText}\r\n自动汉化：{(watcher.Enabled ? "已开启（开机自启）" : "未开启")}";
                }
                btnAuto.Text = watcher.Enabled ? "关闭自动汉化" : "开启自动汉化";
            }
            catch (Exception ex)
            {
                lblStatus.Text = "检测失败：" + ex.Message;
            }
        }

        private void AppendLog(string message)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action<string>(AppendLog), message); return; }
            Core.Log(message);
            txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }
    }
}