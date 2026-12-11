using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using TrayBattery.Models;

namespace TrayBattery.Services
{
    public sealed class ConfigService
    {
        private readonly string _configPath;
        private readonly object _ioLock = new object();

        public bool LastLoadHadIoError { get; private set; }

        public ConfigService(string customConfigPath = null)
        {
            if (!string.IsNullOrWhiteSpace(customConfigPath))
            {
                _configPath = customConfigPath;
            }
            else
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                _configPath = Path.Combine(appData, "TrayBattery", "config.json");
            }
        }

        public string ConfigPath => _configPath;

        public AppConfig Load()
        {
            lock (_ioLock)
            {
                LastLoadHadIoError = false;
                if (!File.Exists(_configPath))
                {
                    var fresh = new AppConfig();
                    fresh.EnsureDefaults();
                    return fresh;
                }

                byte[] bytes;
                if (!TryReadAllBytesWithRetry(_configPath, out bytes))
                {
                    // File exists but is temporarily locked/unreadable; avoid clobbering it on background auto-save
                    LastLoadHadIoError = true;
                    var ioFallback = new AppConfig();
                    ioFallback.EnsureDefaults();
                    return ioFallback;
                }

                try
                {
                    using (var ms = new MemoryStream(bytes))
                    {
                        var serializer = CreateSerializer();
                        var config = serializer.ReadObject(ms) as AppConfig ?? new AppConfig();
                        config.EnsureDefaults();
                        return config;
                    }
                }
                catch
                {
                    TryBackupCorruptFile(_configPath);
                    var fallback = new AppConfig();
                    fallback.EnsureDefaults();
                    return fallback;
                }
            }
        }

        public void Save(AppConfig config, bool isUserInitiated = true)
        {
            if (config == null) return;
            config.EnsureDefaults();

            lock (_ioLock)
            {
                if (!isUserInitiated && LastLoadHadIoError && File.Exists(_configPath))
                {
                    return;
                }

                string dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tempPath = _configPath + ".tmp";
                bool replaced = false;
                try
                {
                    using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var writer = JsonReaderWriterFactory.CreateJsonWriter(fs, Encoding.UTF8, false, true, "  "))
                    {
                        var serializer = CreateSerializer();
                        serializer.WriteObject(writer, config);
                        writer.Flush();
                    }

                    if (File.Exists(_configPath))
                    {
                        File.Replace(tempPath, _configPath, null);
                    }
                    else
                    {
                        File.Move(tempPath, _configPath);
                    }
                    replaced = true;
                    LastLoadHadIoError = false;
                }
                finally
                {
                    if (!replaced)
                    {
                        try
                        {
                            if (File.Exists(tempPath)) File.Delete(tempPath);
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        private static bool TryReadAllBytesWithRetry(string path, out byte[] bytes)
        {
            bytes = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    bytes = File.ReadAllBytes(path);
                    return true;
                }
                catch (IOException)
                {
                    if (attempt < 2) Thread.Sleep(80);
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 2) Thread.Sleep(80);
                }
            }
            return false;
        }

        private static void TryBackupCorruptFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string backupPath = path + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmss");
                if (!File.Exists(backupPath))
                {
                    File.Copy(path, backupPath, overwrite: false);
                }
            }
            catch
            {
            }
        }

        private static DataContractJsonSerializer CreateSerializer()
        {
            return new DataContractJsonSerializer(
                typeof(AppConfig),
                new DataContractJsonSerializerSettings
                {
                    UseSimpleDictionaryFormat = true
                });
        }
    }
}
