using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TrayBattery.Services
{
    public sealed class UpdateCheckResult
    {
        public bool Success { get; set; }
        public bool HasUpdate { get; set; }
        public Version CurrentVersion { get; set; }
        public Version LatestVersion { get; set; }
        public string LatestTag { get; set; }
        public string ReleaseTitle { get; set; }
        public string ReleaseNotes { get; set; }
        public string ReleasePageUrl { get; set; }
        public string InstallerDownloadUrl { get; set; }
        public string InstallerFileName { get; set; }
        public long InstallerSize { get; set; }
        public string InstallerSha256 { get; set; }
        public string PortableDownloadUrl { get; set; }
        public string PortableFileName { get; set; }
        public long PortableSize { get; set; }
        public string PortableSha256 { get; set; }
        public string ErrorMessage { get; set; }
    }

    public static class UpdateService
    {
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/awdawddsad/TrayBattery/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/awdawddsad/TrayBattery/releases";
        private const string TrustedRepoPathPrefix = "/awdawddsad/TrayBattery/";
        private const int MaxRedirects = 5;

        private static readonly string[] TrustedAssetHosts =
        {
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com",
            "github-releases.githubusercontent.com"
        };

        [DataContract]
        private sealed class GitHubReleaseDto
        {
            [DataMember]
            public string tag_name { get; set; }

            [DataMember]
            public string name { get; set; }

            [DataMember]
            public string body { get; set; }

            [DataMember]
            public string html_url { get; set; }

            [DataMember]
            public bool draft { get; set; }

            [DataMember]
            public bool prerelease { get; set; }

            [DataMember]
            public List<GitHubAssetDto> assets { get; set; }
        }

        [DataContract]
        private sealed class GitHubAssetDto
        {
            [DataMember]
            public string name { get; set; }

            [DataMember]
            public string browser_download_url { get; set; }

            [DataMember]
            public long size { get; set; }

            [DataMember]
            public string digest { get; set; }
        }

        internal static bool IsTrustedGitHubHttpsUrl(string url, bool allowAssetHosts)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;

            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) return false;

            string host = uri.Host;
            if (string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase))
            {
                if (!allowAssetHosts)
                {
                    return uri.AbsolutePath.StartsWith(TrustedRepoPathPrefix, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(uri.AbsolutePath, "/awdawddsad/TrayBattery", StringComparison.OrdinalIgnoreCase);
                }
                return uri.AbsolutePath.StartsWith(TrustedRepoPathPrefix, StringComparison.OrdinalIgnoreCase);
            }

            if (!allowAssetHosts) return false;

            for (int i = 0; i < TrustedAssetHosts.Length; i++)
            {
                if (string.Equals(host, TrustedAssetHosts[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        internal static string SanitizeAssetFileName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return null;
            string trimmed = rawName.Trim();
            if (trimmed.Contains("..") || trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0 || trimmed.IndexOf(':') >= 0)
            {
                return null;
            }
            if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return null;
            }
            string fileNameOnly = Path.GetFileName(trimmed);
            if (string.IsNullOrWhiteSpace(fileNameOnly) || !string.Equals(fileNameOnly, trimmed, StringComparison.Ordinal))
            {
                return null;
            }
            return fileNameOnly;
        }

        internal static string BuildSafeUpdateTempPath(bool isInstaller)
        {
            string tempRoot = Path.GetFullPath(Path.GetTempPath());
            string subDir = Path.Combine(tempRoot, "TrayBatteryUpdate_" + Guid.NewGuid().ToString("N"));
            string safeName = isInstaller ? "TrayBattery-Setup.exe" : "TrayBattery-Portable.zip";
            string fullPath = Path.GetFullPath(Path.Combine(subDir, safeName));

            string normalizedRoot = tempRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? tempRoot
                : tempRoot + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("更新暫存路徑超出系統暫存目錄範圍。");
            }
            return fullPath;
        }

        internal static string TryExtractSha256Hex(string digest)
        {
            if (string.IsNullOrWhiteSpace(digest)) return null;
            string cleaned = digest.Trim();
            if (cleaned.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(7).Trim();
            }
            if (cleaned.Length != 64) return null;
            for (int i = 0; i < cleaned.Length; i++)
            {
                char c = cleaned[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex) return null;
            }
            return cleaned.ToLowerInvariant();
        }

        internal static string ComputeFileSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        internal static bool VerifyDownloadedFile(string filePath, long expectedSize, string expectedSha256, out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                errorMessage = "找不到下載的更新檔案。";
                return false;
            }

            var info = new FileInfo(filePath);
            if (expectedSize > 0)
            {
                if (info.Length != expectedSize)
                {
                    errorMessage = "下載檔案大小與發佈資訊不符，已中止更新。";
                    return false;
                }
            }
            else if (info.Length < 102400)
            {
                errorMessage = "下載的更新檔案大小異常，已中止更新。";
                return false;
            }

            string normalizedExpected = TryExtractSha256Hex(expectedSha256);
            if (!string.IsNullOrEmpty(normalizedExpected))
            {
                string actual = ComputeFileSha256(filePath);
                if (!string.Equals(actual, normalizedExpected, StringComparison.OrdinalIgnoreCase))
                {
                    errorMessage = "更新檔案 SHA-256 完整性校驗失敗，已中止更新。";
                    return false;
                }
            }

            return true;
        }

        public static Version GetCurrentVersion()
        {
            Version raw = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
            return new Version(raw.Major, raw.Minor, Math.Max(0, raw.Build));
        }

        public static string GetCurrentVersionDisplay()
        {
            Version v = GetCurrentVersion();
            return string.Format("v{0}.{1}.{2}", v.Major, v.Minor, v.Build);
        }

        public static bool IsInstalledMode(string executablePath = null)
        {
            try
            {
                string path = !string.IsNullOrWhiteSpace(executablePath) ? executablePath : Application.ExecutablePath;
                if (string.IsNullOrWhiteSpace(path)) return false;
                string dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir)) return false;
                return File.Exists(Path.Combine(dir, "unins000.exe"));
            }
            catch
            {
                return false;
            }
        }

        public static bool TryParseVersion(string tag, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(tag)) return false;

            string cleaned = tag.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(1);
            }

            int suffixIdx = cleaned.IndexOfAny(new[] { '-', '+' });
            if (suffixIdx >= 0)
            {
                cleaned = cleaned.Substring(0, suffixIdx);
            }

            string[] parts = cleaned.Split('.');
            if (parts.Length < 2 || parts.Length > 4) return false;

            int major;
            int minor;
            int build = 0;
            if (!int.TryParse(parts[0], out major) || major < 0) return false;
            if (!int.TryParse(parts[1], out minor) || minor < 0) return false;
            if (parts.Length >= 3 && (!int.TryParse(parts[2], out build) || build < 0)) return false;

            version = new Version(major, minor, build);
            return true;
        }

        public static void CheckForUpdatesAsync(Action<UpdateCheckResult> callback)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                UpdateCheckResult result;
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    Version current = GetCurrentVersion();

                    var req = (HttpWebRequest)WebRequest.Create(LatestReleaseApiUrl);
                    req.Method = "GET";
                    req.UserAgent = "TrayBattery/" + current.ToString(3);
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 12000;
                    req.ReadWriteTimeout = 12000;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string json = reader.ReadToEnd();
                        result = ParseReleaseJson(json, current);
                    }
                }
                catch (WebException ex)
                {
                    result = BuildWebErrorResult(ex);
                }
                catch (Exception ex)
                {
                    result = new UpdateCheckResult
                    {
                        Success = false,
                        CurrentVersion = GetCurrentVersion(),
                        ReleasePageUrl = ReleasesPageUrl,
                        ErrorMessage = "檢查更新失敗：" + ex.Message
                    };
                }

                callback?.Invoke(result);
            });
        }

        private static UpdateCheckResult BuildWebErrorResult(WebException ex)
        {
            string msg = "無法連線到 GitHub 檢查更新，請稍後再試。";
            using (var httpResp = ex.Response as HttpWebResponse)
            {
                if (httpResp != null)
                {
                    int code = (int)httpResp.StatusCode;
                    if (code == 404)
                    {
                        msg = "GitHub 上尚未發佈任何可用版本。";
                    }
                    else if (code == 403 || code == 429)
                    {
                        msg = "GitHub API 暫時超過查詢次數限制，請稍後再試或直接開啟網頁查看。";
                    }
                    else
                    {
                        msg = string.Format("GitHub 回應錯誤（HTTP {0}）。", code);
                    }
                }
            }

            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = GetCurrentVersion(),
                ReleasePageUrl = ReleasesPageUrl,
                ErrorMessage = msg
            };
        }

        internal static UpdateCheckResult ParseReleaseJson(string json, Version currentVersion)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    ReleasePageUrl = ReleasesPageUrl,
                    ErrorMessage = "GitHub 回傳空白資料。"
                };
            }

            try
            {
                GitHubReleaseDto dto;
                var serializer = new DataContractJsonSerializer(typeof(GitHubReleaseDto));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    dto = serializer.ReadObject(ms) as GitHubReleaseDto;
                }

                if (dto == null || string.IsNullOrWhiteSpace(dto.tag_name))
                {
                    return new UpdateCheckResult
                    {
                        Success = false,
                        CurrentVersion = currentVersion,
                        ReleasePageUrl = ReleasesPageUrl,
                        ErrorMessage = "無法解析版本資訊。"
                    };
                }

                string safeReleasePageUrl = IsTrustedGitHubHttpsUrl(dto.html_url, allowAssetHosts: false)
                    ? dto.html_url.Trim()
                    : ReleasesPageUrl;

                Version latestVer;
                if (!TryParseVersion(dto.tag_name, out latestVer))
                {
                    return new UpdateCheckResult
                    {
                        Success = false,
                        CurrentVersion = currentVersion,
                        ReleasePageUrl = safeReleasePageUrl,
                        ErrorMessage = "無法辨識遠端版本號：" + dto.tag_name
                    };
                }

                var result = new UpdateCheckResult
                {
                    Success = true,
                    CurrentVersion = currentVersion,
                    LatestVersion = latestVer,
                    LatestTag = string.Format("v{0}.{1}.{2}", latestVer.Major, latestVer.Minor, latestVer.Build),
                    ReleaseTitle = string.IsNullOrWhiteSpace(dto.name) ? dto.tag_name : dto.name,
                    ReleaseNotes = string.IsNullOrWhiteSpace(dto.body) ? "（此版本未填寫更新說明）" : dto.body,
                    ReleasePageUrl = safeReleasePageUrl,
                    HasUpdate = !dto.draft && !dto.prerelease && currentVersion != null && latestVer > currentVersion
                };

                if (dto.assets != null)
                {
                    foreach (var asset in dto.assets)
                    {
                        if (asset == null) continue;
                        string safeAssetName = SanitizeAssetFileName(asset.name);
                        if (string.IsNullOrEmpty(safeAssetName)) continue;
                        if (!IsTrustedGitHubHttpsUrl(asset.browser_download_url, allowAssetHosts: true)) continue;

                        string assetUrl = asset.browser_download_url.Trim();
                        string assetSha256 = TryExtractSha256Hex(asset.digest);

                        if (safeAssetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            if (string.IsNullOrEmpty(result.InstallerDownloadUrl) ||
                                safeAssetName.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                result.InstallerDownloadUrl = assetUrl;
                                result.InstallerFileName = safeAssetName;
                                result.InstallerSize = asset.size;
                                result.InstallerSha256 = assetSha256;
                            }
                        }
                        else if (safeAssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            if (string.IsNullOrEmpty(result.PortableDownloadUrl) ||
                                safeAssetName.IndexOf("Portable", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                result.PortableDownloadUrl = assetUrl;
                                result.PortableFileName = safeAssetName;
                                result.PortableSize = asset.size;
                                result.PortableSha256 = assetSha256;
                            }
                        }
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    ReleasePageUrl = ReleasesPageUrl,
                    ErrorMessage = "解析更新資訊失敗：" + ex.Message
                };
            }
        }

        public static void DownloadFileAsync(
            string url,
            string destPath,
            Action<long, long> onProgress,
            CancellationToken cancelToken,
            Action<bool, string> onCompleted)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok = false;
                string err = null;
                try
                {
                    if (!IsTrustedGitHubHttpsUrl(url, allowAssetHosts: true))
                    {
                        throw new InvalidOperationException("更新下載網址非受信任的 GitHub HTTPS 來源。");
                    }
                    if (string.IsNullOrWhiteSpace(destPath))
                    {
                        throw new InvalidOperationException("無效的下載目的路徑。");
                    }

                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    string dir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    if (File.Exists(destPath))
                    {
                        File.Delete(destPath);
                    }

                    string userAgent = "TrayBattery/" + GetCurrentVersion().ToString(3);
                    string currentUrl = url.Trim();
                    HttpWebResponse finalResponse = null;
                    CancellationTokenRegistration activeAbortReg = default(CancellationTokenRegistration);

                    try
                    {
                        for (int hop = 0; hop <= MaxRedirects; hop++)
                        {
                            if (cancelToken.IsCancellationRequested)
                            {
                                err = "已取消下載。";
                                break;
                            }

                            var req = (HttpWebRequest)WebRequest.Create(currentUrl);
                            req.Method = "GET";
                            req.UserAgent = userAgent;
                            req.Timeout = 20000;
                            req.ReadWriteTimeout = 20000;
                            req.AllowAutoRedirect = false;

                            activeAbortReg.Dispose();
                            activeAbortReg = cancelToken.Register(() =>
                            {
                                try { req.Abort(); } catch { }
                            });

                            var resp = (HttpWebResponse)req.GetResponse();
                            int code = (int)resp.StatusCode;
                            if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                            {
                                string location = resp.Headers["Location"];
                                resp.Dispose();

                                if (string.IsNullOrWhiteSpace(location))
                                {
                                    throw new InvalidOperationException("重導向回應缺少目標網址。");
                                }

                                Uri nextUri;
                                if (!Uri.TryCreate(new Uri(currentUrl), location, out nextUri) ||
                                    !IsTrustedGitHubHttpsUrl(nextUri.AbsoluteUri, allowAssetHosts: true))
                                {
                                    throw new InvalidOperationException("已攔截非 HTTPS 或不受信任的下載重導向目標。");
                                }

                                currentUrl = nextUri.AbsoluteUri;
                                if (hop == MaxRedirects)
                                {
                                    throw new InvalidOperationException("下載重導向次數過多。");
                                }
                                continue;
                            }

                            if (resp.StatusCode != HttpStatusCode.OK)
                            {
                                resp.Dispose();
                                throw new InvalidOperationException(string.Format("伺服器回應異常（HTTP {0}）。", code));
                            }

                            finalResponse = resp;
                            break;
                        }

                        if (finalResponse != null && err == null)
                        {
                            using (finalResponse)
                            using (var netStream = finalResponse.GetResponseStream())
                            using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                long total = finalResponse.ContentLength;
                                byte[] buf = new byte[32768];
                                long received = 0;
                                int lastProgressTick = Environment.TickCount - 100;
                                int read;
                                while ((read = netStream.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (cancelToken.IsCancellationRequested)
                                    {
                                        err = "已取消下載。";
                                        break;
                                    }

                                    fs.Write(buf, 0, read);
                                    received += read;
                                    int nowTick = Environment.TickCount;
                                    if (onProgress != null && ((nowTick - lastProgressTick) >= 50 || (total > 0 && received >= total)))
                                    {
                                        lastProgressTick = nowTick;
                                        onProgress(received, total);
                                    }
                                }

                                if (!cancelToken.IsCancellationRequested && err == null)
                                {
                                    if (total > 0 && received != total)
                                    {
                                        err = "下載檔案不完整，已中止更新。";
                                    }
                                    else
                                    {
                                        fs.Flush();
                                        ok = true;
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        activeAbortReg.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    err = cancelToken.IsCancellationRequested ? "已取消下載。" : ("下載失敗：" + ex.Message);
                }

                if (!ok)
                {
                    TryDeleteTempDownload(destPath);
                }

                onCompleted?.Invoke(ok, err);
            });
        }

        private static void TryDeleteTempDownload(string destPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(destPath) && File.Exists(destPath))
                {
                    File.Delete(destPath);
                }
                string parent = !string.IsNullOrEmpty(destPath) ? Path.GetDirectoryName(destPath) : null;
                if (!string.IsNullOrEmpty(parent) &&
                    Path.GetFileName(parent).StartsWith("TrayBatteryUpdate_", StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(parent))
                {
                    Directory.Delete(parent, recursive: true);
                }
            }
            catch
            {
            }
        }

        public static bool LaunchSilentUpgrade(string downloadedPath, bool isInstaller, out string errorMessage)
        {
            return LaunchSilentUpgrade(downloadedPath, isInstaller, 0, null, out errorMessage);
        }

        public static bool LaunchSilentUpgrade(
            string downloadedPath,
            bool isInstaller,
            long expectedSize,
            string expectedSha256,
            out string errorMessage)
        {
            errorMessage = null;
            if (!VerifyDownloadedFile(downloadedPath, expectedSize, expectedSha256, out errorMessage))
            {
                return false;
            }

            string stageDir = null;
            bool launched = false;
            try
            {
                byte[] magic = new byte[2];
                using (var fs = File.OpenRead(downloadedPath))
                {
                    if (fs.Read(magic, 0, 2) < 2)
                    {
                        errorMessage = "無法讀取更新檔案檔頭。";
                        return false;
                    }
                }

                stageDir = Path.Combine(Path.GetTempPath(), "TrayBatteryUpdateStage_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stageDir);

                int pid = Process.GetCurrentProcess().Id;

                if (isInstaller)
                {
                    if (magic[0] != 0x4D || magic[1] != 0x5A) // 'M','Z'
                    {
                        errorMessage = "下載的安裝檔格式不正確。";
                        return false;
                    }

                    string appDir = (Path.GetDirectoryName(Application.ExecutablePath) ?? string.Empty).TrimEnd('\\');
                    bool needsElevation = RequiresElevationForDirectory(appDir);
                    string ps1Path = Path.Combine(stageDir, "apply_installer.ps1");

                    string script = string.Join(Environment.NewLine, new[]
                    {
                        "$ErrorActionPreference = 'SilentlyContinue'",
                        "Wait-Process -Id ([int]$env:TB_UPD_PID) -Timeout 25",
                        "$argsList = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS', '/FORCECLOSEAPPLICATIONS')",
                        "if ($env:TB_UPD_APPDIR) { $argsList += ('/DIR=\"' + $env:TB_UPD_APPDIR + '\"') }",
                        "if ($env:TB_UPD_ALLUSERS -eq '1') { $argsList += '/ALLUSERS' }",
                        "$startParams = @{ FilePath = $env:TB_UPD_INSTALLER; ArgumentList = $argsList; Wait = $true }",
                        "if ($env:TB_UPD_ALLUSERS -eq '1') { $startParams['Verb'] = 'RunAs' }",
                        "Start-Process @startParams",
                        "if ($env:TB_UPD_INSTALLER -and (Test-Path -LiteralPath $env:TB_UPD_INSTALLER)) { Remove-Item -LiteralPath $env:TB_UPD_INSTALLER -Force }",
                        "if ($env:TB_UPD_DLDIR -and (Test-Path -LiteralPath $env:TB_UPD_DLDIR)) { Remove-Item -LiteralPath $env:TB_UPD_DLDIR -Recurse -Force }",
                        "if ($env:TB_UPD_STAGEDIR -and (Test-Path -LiteralPath $env:TB_UPD_STAGEDIR)) { Remove-Item -LiteralPath $env:TB_UPD_STAGEDIR -Recurse -Force }"
                    });

                    File.WriteAllText(ps1Path, script, new UTF8Encoding(true));

                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + ps1Path + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    psi.EnvironmentVariables["TB_UPD_PID"] = pid.ToString();
                    psi.EnvironmentVariables["TB_UPD_INSTALLER"] = downloadedPath;
                    psi.EnvironmentVariables["TB_UPD_APPDIR"] = appDir;
                    psi.EnvironmentVariables["TB_UPD_ALLUSERS"] = needsElevation ? "1" : "0";
                    psi.EnvironmentVariables["TB_UPD_STAGEDIR"] = stageDir;
                    string dlParent = Path.GetDirectoryName(downloadedPath);
                    psi.EnvironmentVariables["TB_UPD_DLDIR"] = (!string.IsNullOrEmpty(dlParent) &&
                        Path.GetFileName(dlParent).StartsWith("TrayBatteryUpdate_", StringComparison.OrdinalIgnoreCase))
                        ? dlParent
                        : string.Empty;

                    Process.Start(psi);
                    launched = true;
                    return true;
                }

                // Portable ZIP quiet overwrite + relaunch
                if (magic[0] != 0x50 || magic[1] != 0x4B) // 'P','K'
                {
                    errorMessage = "下載的免安裝壓縮檔格式不正確。";
                    return false;
                }

                string stagedExe = Path.Combine(stageDir, "TrayBattery.exe");

                using (ZipArchive archive = ZipFile.OpenRead(downloadedPath))
                {
                    ZipArchiveEntry exeEntry = null;
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.Equals(Path.GetFileName(entry.FullName), "TrayBattery.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            exeEntry = entry;
                            break;
                        }
                    }
                    if (exeEntry == null)
                    {
                        errorMessage = "壓縮包內找不到 TrayBattery.exe。";
                        return false;
                    }
                    exeEntry.ExtractToFile(stagedExe, overwrite: true);
                }

                byte[] exeMagic = new byte[2];
                using (var fs = File.OpenRead(stagedExe))
                {
                    if (fs.Read(exeMagic, 0, 2) < 2 || exeMagic[0] != 0x4D || exeMagic[1] != 0x5A)
                    {
                        errorMessage = "壓縮包內的執行檔格式無效。";
                        return false;
                    }
                }

                string targetExe = Application.ExecutablePath;
                string ps1PortablePath = Path.Combine(stageDir, "apply_update.ps1");

                string portableScript = string.Join(Environment.NewLine, new[]
                {
                    "$ErrorActionPreference = 'SilentlyContinue'",
                    "Wait-Process -Id ([int]$env:TB_UPD_PID) -Timeout 25",
                    "$copied = $false",
                    "for ($i = 0; $i -lt 25; $i++) {",
                    "    try {",
                    "        [System.IO.File]::Copy($env:TB_UPD_SRC, $env:TB_UPD_DST, $true)",
                    "        $copied = $true",
                    "        break",
                    "    } catch {",
                    "        Start-Sleep -Milliseconds 300",
                    "    }",
                    "}",
                    "if ($copied) {",
                    "    if ($env:TB_UPD_ZIP -and (Test-Path -LiteralPath $env:TB_UPD_ZIP)) { Remove-Item -LiteralPath $env:TB_UPD_ZIP -Force }",
                    "    if ($env:TB_UPD_DLDIR -and (Test-Path -LiteralPath $env:TB_UPD_DLDIR)) { Remove-Item -LiteralPath $env:TB_UPD_DLDIR -Recurse -Force }",
                    "} else {",
                    "    try {",
                    "        Add-Type -AssemblyName System.Windows.Forms",
                    "        [System.Windows.Forms.MessageBox]::Show(('無法覆蓋原程式檔案（資料夾可能為唯讀或無寫入權限），已保留下載檔於：' + $env:TB_UPD_ZIP), 'TrayBattery 更新失敗', [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Warning) | Out-Null",
                    "    } catch {}",
                    "}",
                    "if ($env:TB_UPD_DST -and (Test-Path -LiteralPath $env:TB_UPD_DST)) {",
                    "    Start-Process -FilePath $env:TB_UPD_DST",
                    "}",
                    "if ($env:TB_UPD_STAGEDIR -and (Test-Path -LiteralPath $env:TB_UPD_STAGEDIR)) { Remove-Item -LiteralPath $env:TB_UPD_STAGEDIR -Recurse -Force }"
                });

                File.WriteAllText(ps1PortablePath, portableScript, new UTF8Encoding(true));

                var portablePsi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + ps1PortablePath + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                portablePsi.EnvironmentVariables["TB_UPD_PID"] = pid.ToString();
                portablePsi.EnvironmentVariables["TB_UPD_SRC"] = stagedExe;
                portablePsi.EnvironmentVariables["TB_UPD_DST"] = targetExe;
                portablePsi.EnvironmentVariables["TB_UPD_ZIP"] = downloadedPath;
                portablePsi.EnvironmentVariables["TB_UPD_STAGEDIR"] = stageDir;
                string zipParent = Path.GetDirectoryName(downloadedPath);
                portablePsi.EnvironmentVariables["TB_UPD_DLDIR"] = (!string.IsNullOrEmpty(zipParent) &&
                    Path.GetFileName(zipParent).StartsWith("TrayBatteryUpdate_", StringComparison.OrdinalIgnoreCase))
                    ? zipParent
                    : string.Empty;

                Process.Start(portablePsi);
                launched = true;
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = "啟動更新程序失敗：" + ex.Message;
                return false;
            }
            finally
            {
                if (!launched && !string.IsNullOrEmpty(stageDir))
                {
                    try
                    {
                        if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static bool RequiresElevationForDirectory(string appDir)
        {
            if (string.IsNullOrWhiteSpace(appDir)) return false;
            try
            {
                string full = Path.GetFullPath(appDir);
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (!string.IsNullOrEmpty(pf) && full.StartsWith(pf, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrEmpty(pf86) && full.StartsWith(pf86, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch
            {
            }
            return false;
        }
    }
}
