using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace AgyWindowsTray
{
    [DataContract]
    internal sealed class SettingsFile
    {
        [DataMember(IsRequired = true)] internal int SchemaVersion;
        [DataMember(IsRequired = true)] internal bool HideOnMinimize;
        [DataMember] internal bool HideOnClose;
        [DataMember] internal bool HideOnAltF4;
        [DataMember] internal bool ClickPanel;
        [DataMember] internal bool RestoreRecent;
        [DataMember] internal bool Hotkey;
        [DataMember] internal bool HideAtStartup;
        [DataMember] internal bool OnlyWhenBusy;
        [DataMember] internal bool Lightweight;
        [DataMember] internal bool Notify;
        [DataMember] internal bool Quiet;

        internal SettingsFile() { Initialize(); }
        [OnDeserializing] private void Initialize(StreamingContext context) { Initialize(); }
        private void Initialize()
        {
            SchemaVersion = 2;
            HideOnMinimize = HideOnClose = HideOnAltF4 = Notify = true;
        }
        internal SettingsFile Copy() { return (SettingsFile)MemberwiseClone(); }
    }

    internal sealed class SettingsStore
    {
        private const int MaximumBytes = 4096;
        private readonly string directory;
        private readonly string path;
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(SettingsFile));

        internal SettingsStore(string home)
        {
            directory = Path.Combine(home, ".gemini", "antigravity", "plugin_data", Program.PluginId);
            path = Path.Combine(directory, "settings.json");
        }

        internal bool LoadFailed { get; private set; }

        internal SettingsFile Load()
        {
            try
            {
                CheckPaths();
                if (!File.Exists(path)) return new SettingsFile();
                using (var file = File.OpenRead(path))
                {
                    if (file.Length > MaximumBytes) return Default();
                    var content = (SettingsFile)serializer.ReadObject(file);
                    if (content == null || (content.SchemaVersion != 1 && content.SchemaVersion != 2)) return Default();
                    content.SchemaVersion = 2;
                    return content;
                }
            }
            catch (SerializationException) { return Default(); }
            catch (IOException) { return Default(); }
            catch (UnauthorizedAccessException) { return Default(); }
            catch (FormatException) { return Default(); }
        }

        internal void Save(SettingsFile settings)
        {
            CheckPaths();
            Directory.CreateDirectory(directory);
            CheckPaths();
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    serializer.WriteObject(file, settings);
                    if (file.Length > MaximumBytes) throw new IOException("Settings file is too large.");
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                LoadFailed = false;
            }
            finally { File.Delete(temp); }
        }

        private void CheckPaths()
        {
            LocalPaths.CheckDirectoryChain(directory);
            LocalPaths.CheckAttributes(path, false);
            LocalPaths.CheckAttributes(path + ".tmp", false);
        }

        private SettingsFile Default()
        {
            LoadFailed = true;
            return new SettingsFile();
        }
    }
}
