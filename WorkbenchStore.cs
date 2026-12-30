using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Utils;

namespace WeaponWorkbench
{
    public sealed class WorkbenchConfig
    {
        public List<string> AllowedProfileIds { get; set; } = new List<string>();
        public List<string> ExtraEditableBuildIds { get; set; } = new List<string>();
    }

    public sealed class ProfileProtection
    {
        public List<string> Created { get; set; } = new List<string>();
        public List<string> UserEditable { get; set; } = new List<string>();
    }

    public sealed class ProtectionManifest
    {
        public Dictionary<string, ProfileProtection> Profiles { get; set; } = new Dictionary<string, ProfileProtection>(StringComparer.OrdinalIgnoreCase);
    }

    public static class WorkbenchStore
    {
        public const string KnownUserBuildId = "6b34be3601001d3307a9f9c5"; // TRG M10 (confirmed editable by the user)
        public const int MaxNameLength = 40;

        public static WorkbenchCatalog Catalog { get; private set; }
        public static string ModFolder { get; private set; }
        public static string WwwRoot { get; private set; }
        public static WorkbenchConfig Config { get; private set; }
        public static JsonUtil JsonUtil { get; private set; }
        public static Action<string> Warn { get; private set; } = _ => { };
        public static Action<string> Info { get; private set; } = _ => { };
        public static Action<string> Error { get; private set; } = _ => { };

        private static readonly ConcurrentDictionary<string, SemaphoreSlim> ProfileLocks = new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);
        private static readonly object ManifestLock = new object();
        private static ProtectionManifest _manifest = new ProtectionManifest();
        private static string _manifestPath;

        public static void Initialize(string modFolder, WorkbenchCatalog catalog, JsonUtil jsonUtil,
            Action<string> info, Action<string> warn, Action<string> error)
        {
            ModFolder = modFolder;
            WwwRoot = Path.Combine(modFolder, "wwwroot");
            Catalog = catalog;
            JsonUtil = jsonUtil;
            Info = info ?? (_ => { });
            Warn = warn ?? (_ => { });
            Error = error ?? (_ => { });
            LoadConfig();
            LoadManifest();
        }

        public static bool IsCreated(string profileId, string buildId)
        {
            if (string.IsNullOrWhiteSpace(buildId)) return false;
            lock (ManifestLock)
            {
                return _manifest.Profiles.TryGetValue(profileId ?? "", out var p) && p != null &&
                       p.Created.Contains(buildId, StringComparer.OrdinalIgnoreCase);
            }
        }

        public static SemaphoreSlim LockFor(string profileId)
        {
            return ProfileLocks.GetOrAdd(profileId ?? "", _ => new SemaphoreSlim(1, 1));
        }

        public static bool IsProfileAllowed(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId)) return false;
            if (Config?.AllowedProfileIds == null || Config.AllowedProfileIds.Count == 0) return true;
            return Config.AllowedProfileIds.Contains(profileId, StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsEditable(string profileId, string buildId)
        {
            if (string.IsNullOrWhiteSpace(buildId)) return false;
            if (string.Equals(buildId, KnownUserBuildId, StringComparison.OrdinalIgnoreCase)) return true;
            if (Config?.ExtraEditableBuildIds != null && Config.ExtraEditableBuildIds.Contains(buildId, StringComparer.OrdinalIgnoreCase)) return true;
            lock (ManifestLock)
            {
                if (_manifest.Profiles.TryGetValue(profileId ?? "", out var p) && p != null)
                {
                    if (p.Created.Contains(buildId, StringComparer.OrdinalIgnoreCase)) return true;
                    if (p.UserEditable.Contains(buildId, StringComparer.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        public static void MarkCreated(string profileId, string buildId)
        {
            lock (ManifestLock)
            {
                if (!_manifest.Profiles.TryGetValue(profileId ?? "", out var p) || p == null)
                    _manifest.Profiles[profileId ?? ""] = p = new ProfileProtection();
                if (!p.Created.Contains(buildId, StringComparer.OrdinalIgnoreCase)) p.Created.Add(buildId);
                SaveManifest();
            }
        }

        public static void UnmarkCreated(string profileId, string buildId)
        {
            lock (ManifestLock)
            {
                if (_manifest.Profiles.TryGetValue(profileId ?? "", out var p) && p != null)
                {
                    p.Created.RemoveAll(x => string.Equals(x, buildId, StringComparison.OrdinalIgnoreCase));
                    SaveManifest();
                }
            }
        }

        private static void LoadConfig()
        {
            var path = Path.Combine(ModFolder ?? "", "config.json");
            try
            {
                if (File.Exists(path))
                {
                    Config = JsonSerializer.Deserialize<WorkbenchConfig>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }) ?? new WorkbenchConfig();
                }
                else
                {
                    Config = new WorkbenchConfig();
                    File.WriteAllText(path, JsonSerializer.Serialize(Config, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
                }
            }
            catch (Exception ex)
            {
                Warn("读取 config.json 失败，使用默认配置：" + ex.Message);
                Config = new WorkbenchConfig();
            }
        }

        private static void LoadManifest()
        {
            _manifestPath = Path.Combine(ModFolder ?? "", "state", "build-protection.json");
            try
            {
                if (File.Exists(_manifestPath))
                {
                    _manifest = JsonSerializer.Deserialize<ProtectionManifest>(File.ReadAllText(_manifestPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }) ?? new ProtectionManifest();
                    if (_manifest.Profiles == null) _manifest.Profiles = new Dictionary<string, ProfileProtection>(StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    _manifest = new ProtectionManifest();
                    SaveManifest();
                }
            }
            catch (Exception ex)
            {
                Warn("读取保护清单失败，使用空清单：" + ex.Message);
                _manifest = new ProtectionManifest();
            }
        }

        private static void SaveManifest()
        {
            try
            {
                if (string.IsNullOrEmpty(_manifestPath)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(_manifestPath));
                File.WriteAllText(_manifestPath, JsonSerializer.Serialize(_manifest, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
            }
            catch (Exception ex) { Warn("保存保护清单失败：" + ex.Message); }
        }

        public static string BackupBuilds(string profileId, List<WeaponBuild> builds)
        {
            try
            {
                var dir = Path.Combine(ModFolder ?? "", "backups");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, (profileId ?? "unknown") + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".json");
                var json = JsonUtil != null ? JsonUtil.Serialize(builds, true) : JsonSerializer.Serialize(builds, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                File.WriteAllText(file, json ?? "[]");
                return file;
            }
            catch (Exception ex)
            {
                Warn("备份 weaponBuilds 失败：" + ex.Message);
                return null;
            }
        }
    }
}
