using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("DNO-ARC 旧版联机安装器")]
[assembly: System.Reflection.AssemblyProduct("DNO-ARC")]
[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]

namespace DnoArc
{
    sealed class InstallerForm : Form
    {
        readonly Label title, details, status;
        readonly ProgressBar bar;
        readonly Button action;
        readonly LinkLabel fallback;
        CancellationTokenSource cancel;
        readonly Switch job;
        readonly Package package;
        bool busy, done, closeRequested;

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var mutex = new Mutex(true, @"Local\DnoArcRollback26811847", out first))
            try
            {
                if (!first) throw new IOException("安装器已经在运行，请查看已打开的窗口。");
                Application.Run(new InstallerForm(Steam.Detect(), Package.Load()));
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "DNO-ARC", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        Label TextBlock(int y, int height, float size, Color color, string text, FontStyle style = FontStyle.Regular)
        {
            var block = new Label { Text = text, ForeColor = color, Font = new Font("Microsoft YaHei UI", size, style),
                Bounds = new Rectangle(30, y, 552, height), AutoEllipsis = true };
            Controls.Add(block);
            return block;
        }

        internal InstallerForm(Steam steam, Package package)
        {
            this.package = package;
            job = new Switch(steam, package, Report);
            bool backup = job.HasBackup;
            Text = "DNO-ARC  ·  旧版联机安装器";
            BackColor = Color.White;
            ForeColor = Color.FromArgb(21, 39, 56);
            Font = new Font("Microsoft YaHei UI", 10);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(612, 430);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            Color accent = Color.FromArgb(0, 100, 87);
            TextBlock(25, 24, 10, accent, "DNO-ARC     /     STEAM    ·    WINDOWS  x64     /     1.0.1", FontStyle.Bold);
            title = TextBlock(60, 48, 19, ForeColor, job.Interrupted ? "恢复上次中断的切换" :
                backup ? "恢复原游戏" : "回退游戏并安装联机 Mod", FontStyle.Bold);
            details = TextBlock(117, 98, 10, ForeColor, backup ?
                "将原游戏和原有的 Mod 配置放回 Steam 库。旧版联机文件和独立数据仍会保留，下次可再次切换。\n\n请先退出游戏，暂停其他安装操作。" :
                "通过本机 Steam 下载 Build 26811847，并安装 Mod 1.1.17 公开版。\n请保持 Steam 在线，安装完成前不要启动游戏。\n首次下载需在 Steam 和游戏所在盘各留 13 GB，同盘请留 26 GB。");
            TextBlock(218, 52, 9, Color.DimGray, steam.Game);
            status = TextBlock(273, 48, 10, accent, !backup && (Directory.Exists(job.Legacy) || steam.Caches.Any(package.Complete))
                ? "已找到旧版文件，将在本机校验。" : "已识别 Steam 游戏库");
            bar = new ProgressBar { Bounds = new Rectangle(32, 324, 548, 7), Style = ProgressBarStyle.Continuous };
            action = new Button { Bounds = new Rectangle(391, 355, 189, 46), BackColor = accent, ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, Text = backup ? "恢复原游戏" : "回退并安装", Cursor = Cursors.Hand };
            action.FlatAppearance.BorderSize = 0;
            fallback = new LinkLabel { Text = "打开 Steam 控制台查看进度", Bounds = new Rectangle(30, 368, 310, 28),
                LinkColor = accent, Visible = !backup && !Directory.Exists(job.Legacy) };
            fallback.LinkClicked += OpenConsole;
            action.Click += Run;
            Controls.AddRange(new Control[] { action, fallback, bar });
            AcceptButton = action;
            // A fresh double-click starts setup. Restoring or reactivating
            // an existing installation always requires an explicit choice.
            if (!backup && !Directory.Exists(steam.Work)) Shown += Run;
            FormClosing += (s, e) => {
                if (busy && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    closeRequested = true;
                    Stop();
                }
            };
        }

        void Stop()
        {
            cancel.Cancel();
            action.Enabled = false;
            status.Text = "正在停止安装。已交给 Steam 的下载会继续。";
        }

        void OpenConsole(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("steam://open/console") { UseShellExecute = true });
                if (!busy && MessageBox.Show(this, "如果 Steam 没有开始下载，可以手动提交命令。要复制下面的命令吗？\n\n" +
                    Steam.Command + "\n\n在控制台粘贴并回车，等显示 Depot download complete 后再重试安装。", "Steam 控制台", MessageBoxButtons.YesNo)
                    == DialogResult.Yes) Clipboard.SetText(Steam.Command);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, Text); }
        }

        void Report(string message, int percent)
        {
            cancel.Token.ThrowIfCancellationRequested();
            Invoke(new Action(() => {
                status.Text = message + (percent >= 0 ? "    " + percent + "%" : "");
                bar.Style = percent < 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
                bar.Value = Math.Max(0, percent);
                if (percent == 100) action.Enabled = false;
            }));
        }

        async void Run(object sender, EventArgs e)
        {
            if (done) { Close(); return; }
            if (busy) { Stop(); return; }
            busy = true;
            cancel = new CancellationTokenSource();
            bool restore = job.HasBackup;
            action.Enabled = !restore;
            action.Text = restore ? "正在恢复" : "停止安装";
            fallback.Enabled = !restore;
            try
            {
                bool updated = restore && job.Updated();
                if (updated && MessageBox.Show(this, "Steam 已覆盖联机版。恢复会另存当前目录，并放回安装前的备份。之后请在 Steam 验证游戏文件完整性再启动。继续恢复吗？",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    busy = false;
                    Close();
                    return;
                }
                await Task.Run(() => {
                    if (restore) job.Restore(updated);
                    else job.Activate(path => Downloader.Run(job.SteamLibrary, package, path, Report, cancel.Token,
                        () => Downloader.Start(job.SteamLibrary, Report, cancel.Token)));
                });
                title.Text = restore ? "已恢复原游戏" : "旧版联机已就绪";
                details.Text = restore ? (updated ? "请先在 Steam 验证游戏文件完整性，再启动游戏。已另存更新后的目录。\n\n" + job.SteamLibrary.Work :
                    "可从 Steam 启动原游戏。请保留旧版联机数据目录。\n\n" + job.Data) :
                    "请从 Steam 启动游戏，所有玩家使用同一安装包，选择局域网或手动 IP 加入。再次运行本程序可恢复原游戏。\n\n原目录备份在 " + job.Original;
                status.Text = restore ? "原目录已放回 Steam 库。" : "Steam 更新或验证完整性可能会覆盖旧版。";
                fallback.Visible = false;
                bar.Style = ProgressBarStyle.Continuous;
                bar.Value = 100;
                done = true;
            }
            catch (Exception ex)
            {
                if (closeRequested && !job.Interrupted) { busy = false; Close(); return; }
                bar.Style = ProgressBarStyle.Continuous;
                bar.Value = 0;
                bool stopped = cancel.IsCancellationRequested && !job.Interrupted;
                status.Text = stopped ? "安装已停止，Steam 下载可能仍在继续。完成后可点重试。" : "操作未完成。请查看提示后重试。";
                done = job.Interrupted || job.HasBackup != restore;
                if (!stopped) MessageBox.Show(this, ex.GetBaseException().Message +
                    (job.Interrupted ? "\n请再次运行程序恢复备份。\n" + job.Original : ""),
                    "DNO-ARC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { cancel.Dispose(); }
            busy = false;
            action.Text = done ? "关闭" : "重试";
            action.Enabled = fallback.Enabled = true;
        }
    }
}
