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
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]

namespace DnoArc
{
    sealed class InstallerForm : Form
    {
        enum Operation { Install, Launch, Original, Unlock, Remove, Restore }

        readonly Label title, details, status;
        readonly ProgressBar bar;
        readonly Button action, toggle, remove;
        readonly LinkLabel fallback, folder;
        readonly Color accent = Color.FromArgb(0, 100, 87);
        readonly Switch job;
        readonly Package package;
        CancellationTokenSource cancel;
        Operation primary, secondary;
        bool busy, closeRequested;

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
                Bounds = new Rectangle(30, y, 576, height), AutoEllipsis = true, UseMnemonic = false };
            Controls.Add(block);
            return block;
        }

        Button CommandButton(int x, int width, string text, Color color)
        {
            var button = new Button { Bounds = new Rectangle(x, 377, width, 46), FlatStyle = FlatStyle.Flat,
                BackColor = Color.White, ForeColor = color, Text = text, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderColor = Color.FromArgb(203, 217, 220);
            Controls.Add(button);
            return button;
        }

        internal InstallerForm(Steam steam, Package package)
        {
            this.package = package;
            job = new Switch(steam, package, Report);
            Text = "DNO-ARC  ·  旧版联机安装器";
            BackColor = Color.White;
            ForeColor = Color.FromArgb(21, 39, 56);
            Font = new Font("Microsoft YaHei UI", 10);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(636, 452);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            TextBlock(25, 24, 10, accent, "DNO-ARC     /     STEAM    ·    WINDOWS  x64     /     1.1.0", FontStyle.Bold);
            title = TextBlock(60, 48, 19, ForeColor, "", FontStyle.Bold);
            details = TextBlock(117, 95, 10, ForeColor, "");
            TextBlock(216, 48, 9, Color.DimGray, steam.Work);
            status = TextBlock(267, 48, 10, accent, "");
            bar = new ProgressBar { Bounds = new Rectangle(32, 319, 572, 7), Style = ProgressBarStyle.Continuous };
            action = CommandButton(412, 192, "", Color.White);
            action.BackColor = accent;
            action.FlatAppearance.BorderSize = 0;
            toggle = CommandButton(218, 180, "", accent);
            remove = CommandButton(32, 150, "卸载联机版", Color.FromArgb(153, 51, 49));
            fallback = new LinkLabel { Text = "打开 Steam 控制台查看进度", Bounds = new Rectangle(30, 338, 311, 28), LinkColor = accent };
            folder = new LinkLabel { Text = "打开联机版目录", Bounds = new Rectangle(456, 338, 150, 28),
                TextAlign = ContentAlignment.TopRight, LinkColor = accent };
            Controls.AddRange(new Control[] { fallback, folder, bar });
            fallback.LinkClicked += OpenConsole;
            folder.LinkClicked += (s, e) => Open(steam.Work);
            action.Click += (s, e) => { if (busy) Stop(); else Run(primary); };
            toggle.Click += (s, e) => Run(secondary);
            remove.Click += (s, e) => Run(Operation.Remove);
            AcceptButton = action;
            ShowState(null);
            if (!Directory.Exists(steam.Work)) Shown += (s, e) => Run(Operation.Install);
            FormClosing += (s, e) => {
                if (busy && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    closeRequested = true;
                    if (action.Enabled) Stop();
                }
            };
        }

        void ShowState(string message)
        {
            bool backup = job.HasBackup, locked = job.Locked, copy = job.HasCopy;
            folder.Visible = Directory.Exists(job.SteamLibrary.Work);
            fallback.Visible = !backup && !locked && !copy;
            toggle.Visible = !backup && (locked || copy);
            remove.Visible = job.CanRemove;
            action.Enabled = toggle.Enabled = remove.Enabled = true;
            if (backup)
            {
                title.Text = job.Interrupted ? "恢复上次中断的切换" : "检测到旧安装器的备份";
                details.Text = "请先退出游戏并恢复 Steam 原目录。恢复后，可将旧版锁定在独立目录。\n已有的联机数据会保留。如果 Steam 已覆盖旧版，当前目录将另存。";
                primary = Operation.Restore;
                action.Text = "恢复原游戏";
                status.Text = "恢复前请暂停游戏更新。";
            }
            else if (locked)
            {
                title.Text = "联机版已锁定  ·  Build 26811847";
                details.Text = "请从本窗口启动旧版，保持拥有游戏的 Steam 账号在线。\nSteam 库中的启动、更新和验证只针对原版，不会覆盖独立副本。\n联机请使用 Mod 1.1.17 公开版，通过局域网或手动 IP 加入。";
                primary = Operation.Launch;
                secondary = Operation.Unlock;
                action.Text = "启动联机版";
                toggle.Text = "解除版本锁定";
                status.Text = "再次运行本程序可启动、解锁或卸载。";
            }
            else if (copy)
            {
                title.Text = "已解除版本锁定";
                details.Text = "现在由 Steam 安装、更新和启动原版。独立联机副本仍保存在本机。\n重新锁定时会校验旧版文件。若要释放副本占用的空间，请卸载联机版。";
                primary = Operation.Original;
                secondary = Operation.Install;
                action.Text = job.SteamLibrary.HasGame ? "启动 Steam 原版" : "用 Steam 安装原版";
                toggle.Text = "重新锁定旧版";
                status.Text = "存档和联机设置仍保留。";
            }
            else
            {
                title.Text = "安装独立联机版";
                details.Text = "通过本机 Steam 下载 Build 26811847，安装 Mod 1.1.17 公开版。\n无需先装原版。请登录拥有游戏的 Steam 账号，安装时不要启动游戏。\nSteam 缓存和联机副本各需约 13 GB，同盘请预留 26 GB。";
                primary = Operation.Install;
                action.Text = "安装并锁定旧版";
                status.Text = job.SteamLibrary.Caches.Any(package.Complete) ? "已找到旧版缓存，将在本机校验。" : "已识别 Steam 游戏库。";
            }
            if (message != null) status.Text = message;
        }

        void Stop()
        {
            cancel.Cancel();
            action.Enabled = false;
            status.Text = "正在停止操作。已交给 Steam 的下载可能继续。";
        }

        void Open(string target)
        {
            try { using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { } }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        void OpenConsole(object sender, LinkLabelLinkClickedEventArgs e)
        {
            Open("steam://open/console");
            try
            {
                if (!busy && MessageBox.Show(this, "如果 Steam 没有开始下载，可以手动提交命令。要复制下面的命令吗？\n\n" +
                    Steam.Command + "\n\n在控制台粘贴并回车，等显示 Depot download complete 后再重试安装。", "Steam 控制台", MessageBoxButtons.YesNo)
                    == DialogResult.Yes) Clipboard.SetText(Steam.Command);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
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

        bool Confirm(string text)
        {
            return MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        bool ConfirmRemoval(out bool cleanCache)
        {
            cleanCache = false;
            const string summary = "将卸载独立游戏副本、Mod 和加载器，解除版本锁定。\n保留原版、存档、改过的配置和其他个人文件。";
            string cache = job.RecordedCache();
            if (!Directory.Exists(cache)) return Confirm(summary + "\n\nSteam 缓存会保留。确认卸载吗？");
            DialogResult choice = MessageBox.Show(this, summary +
                "\n\n是否同时清理本次新下载的 Steam 缓存（约 12 GB）？\n" + cache +
                "\n\n是  ·  卸载并清理缓存，下次需要重新下载\n否  ·  仅卸载，保留缓存\n取消  ·  不做任何更改",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button3);
            cleanCache = choice == DialogResult.Yes;
            return choice == DialogResult.Yes || choice == DialogResult.No;
        }

        async void Run(Operation op)
        {
            if (busy) return;
            if (op == Operation.Original) { Open(job.SteamLibrary.OriginalUri); return; }
            if (op == Operation.Unlock && !Confirm("解除版本锁定，改用 Steam 管理的原版？\n\n本机保留旧版副本，可随时重新锁定。")) return;
            busy = true;
            cancel = new CancellationTokenSource();
            action.Enabled = op == Operation.Install || op == Operation.Launch;
            action.Text = action.Enabled ? "停止操作" : "正在处理";
            toggle.Enabled = remove.Enabled = false;
            bar.Value = 0;
            string message = null;
            try
            {
                bool cleanCache = false;
                if (op == Operation.Remove && !ConfirmRemoval(out cleanCache)) return;
                bool updated = op == Operation.Restore && job.Updated();
                if (updated && !Confirm("游戏目录已变化。恢复会另存当前目录，并放回安装前的备份。之后请在 Steam 验证游戏文件完整性再启动。继续恢复吗？")) return;
                await Task.Run(() => {
                    var steam = job.SteamLibrary;
                    switch (op)
                    {
                        case Operation.Install:
                            job.Activate(path => Downloader.Run(steam, package, path, Report, cancel.Token,
                                () => Downloader.Start(steam, Report, cancel.Token), recordCache: job.RecordCache));
                            message = "安装完成。今后请运行本程序，点击“启动联机版”。";
                            break;
                        case Operation.Launch:
                            Downloader.EnsureClient(steam, Report, cancel.Token);
                            Report("正在检查联机版启动文件", -1);
                            var start = job.LaunchInfo();
                            cancel.Token.ThrowIfCancellationRequested();
                            using (Process.Start(start)) { }
                            message = "已请求启动独立联机版。首次启动可能需要较长时间。";
                            break;
                        case Operation.Unlock:
                            job.Unlock();
                            break;
                        case Operation.Remove:
                            job.Uninstall(cleanCache);
                            message = cleanCache ? "联机版和本次下载缓存已移除。已有玩家数据已保留。" :
                                "联机版已卸载。Steam 下载缓存和已有玩家数据已保留。";
                            break;
                        case Operation.Restore:
                            job.Restore(updated);
                            message = updated ? "原目录已恢复，更新后的目录已另存。请先在 Steam 验证原版完整性。" :
                                "原目录已恢复。现在可以锁定独立联机版。";
                            break;
                    }
                });
                bar.Value = 100;
            }
            catch (Exception ex)
            {
                bar.Value = 0;
                message = cancel.IsCancellationRequested ? "操作已停止。Steam 下载可能仍在继续。" : "操作未完成。请查看提示后重试。";
                if (!cancel.IsCancellationRequested) MessageBox.Show(this, ex.GetBaseException().Message +
                    (job.Interrupted ? "\n请恢复备份。\n" + job.Original : ""),
                    "DNO-ARC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                cancel.Dispose();
                busy = false;
                bar.Style = ProgressBarStyle.Continuous;
                if (closeRequested) Close();
                else ShowState(message);
            }
        }
    }
}
