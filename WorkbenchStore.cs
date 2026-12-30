using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace WeaponWorkbench
{
    public sealed class WorkbenchConfig
    {
        public List<string> AllowedProfileIds { get; set; } = new List<string>();
    }

    public sealed class ProfileProtection
    {
        // 0.0.3-alpha: only records presets created by this tool, used for the source badge.
        public List<string> Created { get; set; } = new List<string>();
    }

    public sealed class ProtectionManifest
    {
        public Dictionary<string, ProfileProtection> Profiles { get; set; } = new Dictionary<string, ProfileProtection>(StringComparer.OrdinalIgnoreCase);
    }

    public static class WorkbenchStore
    {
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

        private static readonly object CatalogLock = new object();
        private static TemplateTable _templates;
        private static LocaleTable _locales;
        private static GlobalTable _globals;
        public static DateTime CatalogBuiltAt { get; private set; }
        public static string CatalogHash { get; private set; } = "";
        public static double CatalogBuildMs { get; private set; }
        public static string CatalogError { get; private set; } = "";

        public static void Initialize(string modFolder, JsonUtil jsonUtil,
            Action<string> info, Action<string> warn, Action<string> error)
        {
            ModFolder = modFolder;
            WwwRoot = Path.Combine(modFolder, "wwwroot");
            JsonUtil = jsonUtil;
            Info = info ?? (_ => { });
            Warn = warn ?? (_ => { });
            Error = error ?? (_ => { });
            LoadConfig();
            LoadManifest();
        }

        /// <summary>
        /// 0.0.2-preview: keep the template references and build the catalog lazily on the first API request.
        /// BetterAttachments (and similar mods) patch TemplateTable in their own OnLoadAsync; building earlier
        /// produced stale raw values (SRD9 -1 instead of -8, OP-SKS ergo 36 instead of 91).
        /// </summary>
        public static void SetSources(TemplateTable templates, LocaleTable locales, GlobalTable globals)
        {
            _templates = templates;
            _locales = locales;
            _globals = globals;
        }

        public static bool EnsureCatalog()
        {
            if (Catalog != null) return true;
            lock (CatalogLock)
            {
                if (Catalog != null) return true;
                return BuildCatalogLocked();
            }
        }

        public static bool RebuildCatalog()
        {
            lock (CatalogLock)
            {
                Catalog = null;
                return BuildCatalogLocked();
            }
        }

        private static bool BuildCatalogLocked()
        {
            if (_templates == null)
            {
                CatalogError = "TemplateTable 尚未注入";
                return false;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var cat = CatalogBuilder.Build(_templates, _locales, _globals, JsonUtil, m => Warn(m));
                Catalog = cat;
                sw.Stop();
                CatalogBuiltAt = DateTime.Now;
                CatalogBuildMs = Math.Round(sw.Elapsed.TotalMilliseconds, 0);
                CatalogHash = ComputeHash(cat);
                CatalogError = "";
                Info("[WeaponWorkbench] catalog built at " + CatalogBuiltAt.ToString("HH:mm:ss.fff") +
                     ", weapons=" + cat.Weapons.Count + ", items=" + cat.Items.Count +
                     ", buildMs=" + CatalogBuildMs + ", hash=" + CatalogHash);
                return true;
            }
            catch (Exception ex)
            {
                CatalogError = ex.Message;
                Error("[WeaponWorkbench] catalog build failed: " + ex);
                return false;
            }
        }

        private static string ComputeHash(WorkbenchCatalog cat)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var kv in cat.Items.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    var it = kv.Value;
                    sb.Append(it.Tpl).Append('|').Append(it.Ergo.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))
                      .Append('|').Append(it.Recoil.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))
                      .Append('|').Append(it.Weight.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                }
                using var sha = SHA256.Create();
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return Convert.ToHexString(bytes).Substring(0, 16).ToLowerInvariant();
            }
            catch { return ""; }
        }

        public static object CatalogVersion()
        {
            var cat = Catalog;
            var samples = new List<object>();
            if (cat != null)
            {
                void Add(string tpl, string label)
                {
                    if (cat.Items.TryGetValue(tpl, out var it))
                        samples.Add(new { label, tpl, ergo = it.Ergo, recoil = it.Recoil, weight = it.Weight });
                }
                Add("5c6165902e22160010261b28", "SRD9 消音器");
                Add("57cffb66245977632f391a99", "Magpul M-LOK AFG 前握把");
                Add("5a7828548dc32e5a9c28b516", "M870");
            }
            int autoWeapons = 0, factoryBasis = 0;
            if (cat != null)
            {
                foreach (var tpl in cat.Weapons)
                {
                    if (!ClassPolicies.IsAutoClass(cat.Items[tpl].ClassKey)) continue;
                    autoWeapons++;
                    if (cat.Factory.TryGetValue(tpl, out var f) && f.Mods.Count > 0) factoryBasis++;
                }
            }
            return new
            {
                builtAt = CatalogBuiltAt == default ? null : CatalogBuiltAt.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                buildMs = CatalogBuildMs,
                hash = CatalogHash,
                error = CatalogError,
                weapons = cat?.Weapons.Count ?? 0,
                items = cat?.Items.Count ?? 0,
                samples,
                recommendBasis = "factory",
                recommend = new
                {
                    autoWeapons,
                    factoryBasis,
                    bareFallback = autoWeapons - factoryBasis,
                    classes = cat?.RecommendBounds.Count ?? 0
                },
                skillsExtended = new
                {
                    loaded = SkillsExtendedConfig.Loaded,
                    path = SkillsExtendedConfig.SourcePath,
                    rules = SkillsExtendedConfig.Describe()
                }
            };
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

        /// <summary>
        /// 0.0.3-alpha: everything inside userbuilds.weaponBuilds belongs to the profile (SPT default presets
        /// plus user presets) and is editable. Vanilla base presets live in globals.ItemPresets and never appear here.
        /// </summary>
        public static bool IsEditable(string profileId, string buildId)
        {
            return !string.IsNullOrWhiteSpace(buildId);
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
