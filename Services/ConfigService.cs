using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using TrayBattery.Models;

namespace TrayBattery.Services
{
    public sealed class ConfigService
    {
        private readonly string _configPath;
        private readonly object _ioLock = new object();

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
                try
                {
                    if (!File.Exists(_configPath))
                    {
                        var fresh = new AppConfig();
                        fresh.EnsureDefaults();
                        return fresh;
                    }

                    byte[] bytes = File.ReadAllBytes(_configPath);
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
                    var fallback = new AppConfig();
                    fallback.EnsureDefaults();
                    return fallback;
                }
            }
        }

        public void Save(AppConfig config)
        {
            if (config == null) return;
            config.EnsureDefaults();

            lock (_ioLock)
            {
                string dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tempPath = _configPath + ".tmp";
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
