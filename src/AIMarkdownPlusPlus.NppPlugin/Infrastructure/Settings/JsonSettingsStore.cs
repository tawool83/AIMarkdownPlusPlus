using System;
using System.IO;
using System.Text;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace AIMarkdownPlusPlus.Infrastructure.Settings
{
    /// <summary>
    /// settings.json에 설정을 읽고 쓴다. Design Ref: §3.1
    ///
    /// - 파일이 없으면 기본값으로 시작한다.
    /// - 파일이 깨졌으면 settings.json.bak으로 옮기고 기본값으로 시작한다.
    /// - 저장은 임시 파일에 쓴 뒤 교체한다. 쓰는 도중에 꺼져도 기존 파일이 남는다.
    /// - 저장에 실패해도 예외를 던지지 않는다. 메모리의 설정은 바뀐 채로 유지된다.
    /// </summary>
    public sealed class JsonSettingsStore : ISettingsStore
    {
        public const string FileName = "settings.json";

        private static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            MissingMemberHandling = MissingMemberHandling.Ignore,
            // 기본값이 있는 배열에 파일의 값을 덧붙이지 않고 바꿔 넣는다.
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            Converters = { new StringEnumConverter() },
        };

        private readonly string _path;

        public JsonSettingsStore(string directory)
        {
            _path = Path.Combine(directory, FileName);
            Current = Load();
        }

        public string FilePath => _path;

        public PluginSettings Current { get; private set; }

        public event Action<PluginSettings> Changed;

        public void Update(Action<PluginSettings> change)
        {
            if (change == null) throw new ArgumentNullException(nameof(change));

            change(Current);
            Current.Normalize();
            Save();

            Action<PluginSettings> handler = Changed;
            if (handler != null) handler(Current);
        }

        private PluginSettings Load()
        {
            if (!File.Exists(_path)) return new PluginSettings();

            try
            {
                string json = File.ReadAllText(_path, Encoding.UTF8);
                PluginSettings settings = JsonConvert.DeserializeObject<PluginSettings>(json, SerializerSettings);
                if (settings == null) throw new JsonException("settings file is empty");

                settings.Normalize();
                return settings;
            }
            catch (Exception ex)
            {
                Logger.Error("Settings file is unreadable, starting with defaults", ex);
                BackupBrokenFile();
                return new PluginSettings();
            }
        }

        private void BackupBrokenFile()
        {
            try
            {
                string backup = _path + ".bak";
                if (File.Exists(backup)) File.Delete(backup);
                File.Move(_path, backup);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not back up the broken settings file", ex);
            }
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));

                string temp = _path + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(Current, SerializerSettings), new UTF8Encoding(false));

                if (File.Exists(_path))
                {
                    File.Replace(temp, _path, null);
                }
                else
                {
                    File.Move(temp, _path);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save settings", ex);
            }
        }
    }
}
