using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public sealed class UpdateDialogForm : Form
    {
        private readonly UpdateCheckResult _result;
        private readonly ThemePalette _palette;
        private readonly bool _isInstalledMode;
        private readonly string _downloadUrl;
        private readonly string _downloadFileName;
        private readonly long _downloadExpectedSize;
        private readonly string _downloadExpectedSha256;
        private readonly bool _downloadIsInstaller;

        private readonly Font _baseFont;
        private readonly Font _titleFont;

        private Label _titleLabel;
        private Label _versionLabel;
        private TextBox _notesBox;
        private ProgressBar _progressBar;
        private Label _statusLabel;
        private Button _updateBtn;
        private Button _githubBtn;
        private Button _cancelBtn;

        private CancellationTokenSource _cts;
        private bool _isDownloading;

        public bool UpdateLaunched { get; private set; }

        public UpdateDialogForm(UpdateCheckResult result, ThemePalette palette)
        {
            _result = result ?? new UpdateCheckResult();
            _palette = palette;
            _isInstalledMode = UpdateService.IsInstalledMode();

            if (_isInstalledMode && !string.IsNullOrEmpty(_result.InstallerDownloadUrl))
            {
                _downloadUrl = _result.InstallerDownloadUrl;
                _downloadFileName = string.IsNullOrEmpty(_result.InstallerFileName) ? "TrayBattery-Setup.exe" : _result.InstallerFileName;
                _downloadExpectedSize = _result.InstallerSize;
                _downloadExpectedSha256 = _result.InstallerSha256;
                _downloadIsInstaller = true;
            }
            else if (!string.IsNullOrEmpty(_result.PortableDownloadUrl))
            {
                _downloadUrl = _result.PortableDownloadUrl;
                _downloadFileName = string.IsNullOrEmpty(_result.PortableFileName) ? "TrayBattery-Portable.zip" : _result.PortableFileName;
                _downloadExpectedSize = _result.PortableSize;
                _downloadExpectedSha256 = _result.PortableSha256;
                _downloadIsInstaller = false;
            }
            else if (!string.IsNullOrEmpty(_result.InstallerDownloadUrl))
            {
                _downloadUrl = _result.InstallerDownloadUrl;
                _downloadFileName = string.IsNullOrEmpty(_result.InstallerFileName) ? "TrayBattery-Setup.exe" : _result.InstallerFileName;
                _downloadExpectedSize = _result.InstallerSize;
                _downloadExpectedSha256 = _result.InstallerSha256;
                _downloadIsInstaller = true;
            }

            SuspendLayout();
            _baseFont = new Font("Microsoft JhengHei UI", 9.5f);
            _titleFont = new Font("Microsoft JhengHei UI", 12.5f, FontStyle.Bold);

            Text = "TrayBattery 版本更新";
            Width = 486;
            Height = 382;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = _baseFont;
            UiDrawingHelper.ApplyAppIcon(this);

            BuildLayout();
            UiDrawingHelper.EnableDpiScaling(this);
            ResumeLayout(false);
            PerformLayout();
            ApplyTheme();
        }

        private void BuildLayout()
        {
            string tag = string.IsNullOrWhiteSpace(_result.LatestTag) ? "新版本" : _result.LatestTag;
            string currentVer = _result.CurrentVersion != null
                ? string.Format("v{0}.{1}.{2}", _result.CurrentVersion.Major, _result.CurrentVersion.Minor, _result.CurrentVersion.Build)
                : UpdateService.GetCurrentVersionDisplay();
            string modeDesc = _downloadIsInstaller ? "安裝版靜默升級" : "免安裝版自動覆蓋";

            _titleLabel = new Label
            {
                Text = "發現新版本 " + tag,
                Font = _titleFont,
                Location = new Point(18, 16),
                Width = 434,
                Height = 28
            };

            _versionLabel = new Label
            {
                Text = string.IsNullOrEmpty(_downloadUrl)
                    ? string.Format("目前版本 {0}  →  最新版本 {1}", currentVer, tag)
                    : string.Format("目前版本 {0}  →  最新版本 {1}（{2}）", currentVer, tag, modeDesc),
                Location = new Point(18, 46),
                Width = 434,
                Height = 20
            };

            _notesBox = new TextBox
            {
                Location = new Point(18, 76),
                Width = 434,
                Height = 166,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Text = NormalizeNewlines(_result.ReleaseNotes)
            };

            _progressBar = new ProgressBar
            {
                Location = new Point(18, 254),
                Width = 434,
                Height = 14,
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous,
                Visible = false
            };

            _statusLabel = new Label
            {
                Text = string.IsNullOrEmpty(_downloadUrl)
                    ? "此版本未附帶自動更新檔案，請點選「開啟 GitHub 下載頁」手動下載。"
                    : "點擊「立即更新」後將自動下載並靜默升級重啟。",
                Location = new Point(18, 274),
                Width = 434,
                Height = 22
            };

            _updateBtn = new Button
            {
                Text = "立即更新",
                Location = new Point(18, 304),
                Width = 116,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Enabled = !string.IsNullOrEmpty(_downloadUrl)
            };
            _updateBtn.FlatAppearance.BorderSize = 0;
            _updateBtn.Click += OnUpdateClicked;

            _githubBtn = new Button
            {
                Text = "開啟 GitHub 頁面",
                Location = new Point(144, 304),
                Width = 136,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _githubBtn.FlatAppearance.BorderSize = 0;
            _githubBtn.Click += OnOpenGitHubClicked;

            _cancelBtn = new Button
            {
                Text = "稍後",
                Location = new Point(362, 304),
                Width = 90,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _cancelBtn.FlatAppearance.BorderSize = 0;
            _cancelBtn.Click += OnCancelClicked;

            Controls.Add(_titleLabel);
            Controls.Add(_versionLabel);
            Controls.Add(_notesBox);
            Controls.Add(_progressBar);
            Controls.Add(_statusLabel);
            Controls.Add(_updateBtn);
            Controls.Add(_githubBtn);
            Controls.Add(_cancelBtn);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                OnCancelClicked(this, EventArgs.Empty);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ApplyTheme()
        {
            BackColor = _palette.WindowBackground;
            ForeColor = _palette.PrimaryText;
            _titleLabel.ForeColor = _palette.PrimaryText;
            _versionLabel.ForeColor = _palette.SecondaryText;
            _statusLabel.ForeColor = _palette.SecondaryText;
            _notesBox.BackColor = _palette.CardBackground;
            _notesBox.ForeColor = _palette.PrimaryText;

            _updateBtn.BackColor = _updateBtn.Enabled ? _palette.AccentColor : _palette.ButtonBackground;
            _updateBtn.ForeColor = _updateBtn.Enabled ? Color.White : _palette.MutedText;
            _githubBtn.BackColor = _palette.ButtonBackground;
            _githubBtn.ForeColor = _palette.PrimaryText;
            _cancelBtn.BackColor = _palette.ButtonBackground;
            _cancelBtn.ForeColor = _palette.PrimaryText;

            UiDrawingHelper.ApplyDwmDarkAndCorners(Handle, _palette.IsDarkApp, roundedCorners: false);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _cts?.Cancel();
            base.OnFormClosing(e);
        }

        private void OnOpenGitHubClicked(object sender, EventArgs e)
        {
            try
            {
                string candidate = _result.ReleasePageUrl;
                string url = UpdateService.IsTrustedGitHubHttpsUrl(candidate, allowAssetHosts: false)
                    ? candidate.Trim()
                    : UpdateService.ReleasesPageUrl;
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "無法開啟瀏覽器：" + ex.Message, "TrayBattery", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnCancelClicked(object sender, EventArgs e)
        {
            if (_isDownloading)
            {
                _cancelBtn.Enabled = false;
                _cts?.Cancel();
                _statusLabel.Text = "正在取消下載...";
                return;
            }
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void OnUpdateClicked(object sender, EventArgs e)
        {
            if (_isDownloading || string.IsNullOrEmpty(_downloadUrl)) return;

            _isDownloading = true;
            _cts = new CancellationTokenSource();
            _updateBtn.Enabled = false;
            _updateBtn.BackColor = _palette.ButtonBackground;
            _updateBtn.ForeColor = _palette.MutedText;
            _cancelBtn.Text = "取消下載";
            _progressBar.Value = 0;
            _progressBar.Visible = true;
            _statusLabel.Text = "正在連線並準備下載 " + _downloadFileName + "...";

            string tempPath = UpdateService.BuildSafeUpdateTempPath(_downloadIsInstaller);
            UpdateService.DownloadFileAsync(
                _downloadUrl,
                tempPath,
                (received, total) => SafeUiInvoke(() =>
                {
                    if (total > 0)
                    {
                        int pct = (int)Math.Max(0, Math.Min(100, received * 100L / total));
                        _progressBar.Style = ProgressBarStyle.Continuous;
                        _progressBar.Value = pct;
                        _statusLabel.Text = string.Format("正在下載... {0}% ({1:0.0} / {2:0.0} MB)",
                            pct, received / (1024.0 * 1024.0), total / (1024.0 * 1024.0));
                    }
                    else
                    {
                        _progressBar.Style = ProgressBarStyle.Marquee;
                        _statusLabel.Text = string.Format("正在下載... ({0:0.0} MB)", received / (1024.0 * 1024.0));
                    }
                }),
                _cts.Token,
                (ok, err) => SafeUiInvoke(() => OnDownloadFinished(ok, err, tempPath)));
        }

        private void OnDownloadFinished(bool ok, string err, string tempPath)
        {
            _isDownloading = false;
            _cts?.Dispose();
            _cts = null;
            _cancelBtn.Enabled = true;

            if (!ok)
            {
                _progressBar.Visible = false;
                _statusLabel.Text = string.IsNullOrWhiteSpace(err) ? "下載失敗，請改用 GitHub 網頁下載。" : err;
                _updateBtn.Enabled = true;
                _updateBtn.BackColor = _palette.AccentColor;
                _updateBtn.ForeColor = Color.White;
                _cancelBtn.Text = "稍後";
                return;
            }

            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.Value = 100;
            _statusLabel.Text = "下載完成，正在驗證並啟動靜默升級...";

            string launchErr;
            if (UpdateService.LaunchSilentUpgrade(tempPath, _downloadIsInstaller, _downloadExpectedSize, _downloadExpectedSha256, out launchErr))
            {
                UpdateLaunched = true;
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                _progressBar.Visible = false;
                _statusLabel.Text = launchErr ?? "無法啟動升級程序。";
                _updateBtn.Enabled = true;
                _updateBtn.BackColor = _palette.AccentColor;
                _updateBtn.ForeColor = Color.White;
                _cancelBtn.Text = "稍後";
            }
        }

        private void SafeUiInvoke(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(action);
            }
            catch
            {
            }
        }

        private static string NormalizeNewlines(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cts?.Dispose();
                _baseFont?.Dispose();
                _titleFont?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
