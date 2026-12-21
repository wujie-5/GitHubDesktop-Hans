using System;
using System.IO;
using System.Windows.Forms;

namespace GitHubDesktopHans
{
    /// <summary>
    /// 自动汉化守护：定时检查最新版本目录，发现「原版文件 + 应用未运行」就自动打补丁。
    /// 应用升级后 Squirrel 会生成新的 app-&lt;版本&gt; 目录，这里就会自动补上。
    /// </summary>
    public sealed class AutoWatcher : IDisposable
    {
        private readonly System.Windows.Forms.Timer timer;
        private string lastVersion;
        private long lastSize = -1;
        private DateTime lastAttempt = DateTime.MinValue;
        private DateTime lastErrorTime = DateTime.MinValue;

        public event Action<string> Message;
        public bool Enabled { get; private set; }

        public AutoWatcher(int intervalSeconds = 5)
        {
            timer = new System.Windows.Forms.Timer { Interval = Math.Max(2, intervalSeconds) * 1000 };
            timer.Tick += (_, __) => Tick();
        }

        public void Start()
        {
            Enabled = true;
            timer.Start();
            Message?.Invoke("自动汉化已开启：应用更新后会静默重新汉化");
        }

        public void Stop()
        {
            Enabled = false;
            timer.Stop();
        }

        private void Tick()
        {
            try
            {
                var dirs = Core.DiscoverAppDirs();
                if (dirs.Count == 0) return;
                var (appDir, version) = dirs[0];

                if (Core.IsAppRunning()) return;                 // 写文件前应用必须退出
                if (!Core.IsPristineDir(appDir)) return;         // 已经是汉化状态

                var renderer = Path.Combine(appDir, "renderer.js");
                if (!File.Exists(renderer)) return;
                var size = new FileInfo(renderer).Length;

                // 文件刚出现/正在写入时不动手：等连续两轮尺寸一致
                if (version != lastVersion || size != lastSize)
                {
                    lastVersion = version;
                    lastSize = size;
                    return;
                }

                if ((DateTime.UtcNow - lastAttempt).TotalSeconds < 60) return;   // 失败后至少隔 60 秒再试
                lastAttempt = DateTime.UtcNow;

                var result = Core.Patch(closeApp: false);
                Message?.Invoke(result.Message);
                if (result.Ok) Core.PruneBackups();
            }
            catch (Exception ex)
            {
                if ((DateTime.UtcNow - lastErrorTime).TotalSeconds > 60)
                {
                    lastErrorTime = DateTime.UtcNow;
                    Message?.Invoke("自动汉化异常：" + ex.Message);
                }
            }
        }

        public void Dispose()
        {
            timer?.Dispose();
        }
    }
}
