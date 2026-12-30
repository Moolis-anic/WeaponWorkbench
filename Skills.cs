using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;

namespace WeaponWorkbench
{
    public sealed class ProficiencyRule
    {
        public string Key { get; set; } = "";       // NATO / WARSAW
        public string Label { get; set; } = "";     // 北约 / 华约
        public string SkillId { get; set; } = "";   // UsecArsystems / BearAksystems
        public double ErgoPerLevel { get; set; }    // percent of base ergonomics per level
        public double RecoilPerLevel { get; set; }  // percent recoil reduction per level
        public HashSet<string> Weapons { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads SkillsExtended's SkillsConfig.json (NatoWeapons / EasternWeapons) so the workbench can apply the
    /// same proficiency bonus the game shows on the weapon modding screen. Missing mod/config degrades to no bonus.
    /// </summary>
    public static class SkillsExtendedConfig
    {
        private static readonly object Gate = new object();
        private static DateTime _mtime = DateTime.MinValue;
        private static Dictionary<string, ProficiencyRule> _byWeapon = new Dictionary<string, ProficiencyRule>(StringComparer.OrdinalIgnoreCase);
        private static List<ProficiencyRule> _rules = new List<ProficiencyRule>();
        private static string _lastPath = "";
        private static bool _lastLoaded;

        public static bool Loaded { get { EnsureLoaded(); lock (Gate) return _lastLoaded; } }
        public static string SourcePath { get { EnsureLoaded(); lock (Gate) return _lastPath; } }
        public static int RuleCount { get { lock (Gate) return _rules.Count; } }

        public static ProficiencyRule Find(string weaponTpl)
        {
            if (string.IsNullOrEmpty(weaponTpl)) return null;
            EnsureLoaded();
            lock (Gate)
            {
                return _byWeapon.TryGetValue(weaponTpl, out var rule) ? rule : null;
            }
        }

        public static List<object> Describe()
        {
            EnsureLoaded();
            lock (Gate)
            {
                return _rules.Select(r => (object)new
                {
                    key = r.Key, label = r.Label, skillId = r.SkillId,
                    ergoPerLevel = r.ErgoPerLevel, recoilPerLevel = r.RecoilPerLevel, weaponCount = r.Weapons.Count
                }).ToList();
            }
        }

        public static void EnsureLoaded()
        {
            string path = Locate();
            lock (Gate)
            {
                DateTime mtime = DateTime.MinValue;
                try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) mtime = File.GetLastWriteTimeUtc(path); } catch { }
                if (path == _lastPath && mtime == _mtime && (_lastLoaded || string.IsNullOrEmpty(path))) return;
                _lastPath = path;
                _mtime = mtime;
                _byWeapon = new Dictionary<string, ProficiencyRule>(StringComparer.OrdinalIgnoreCase);
                _rules = new List<ProficiencyRule>();
                _lastLoaded = false;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    var root = doc.RootElement;
                    LoadRule(root, "NatoWeapons", "NATO", "北约", "UsecArsystems");
                    LoadRule(root, "EasternWeapons", "WARSAW", "华约", "BearAksystems");
                    _lastLoaded = true;
                    WorkbenchStore.Info("SkillsExtended 熟练度配置已加载：" + path + "（北约 " +
                        _rules.FirstOrDefault(r => r.Key == "NATO")?.Weapons.Count + " 把，华约 " +
                        _rules.FirstOrDefault(r => r.Key == "WARSAW")?.Weapons.Count + " 把）");
                }
                catch (Exception ex)
                {
                    WorkbenchStore.Warn("读取 SkillsExtended 配置失败，熟练度修正停用：" + ex.Message);
                    _byWeapon = new Dictionary<string, ProficiencyRule>(StringComparer.OrdinalIgnoreCase);
                    _rules = new List<ProficiencyRule>();
                    _lastLoaded = false;
                }
            }
        }

        private static void LoadRule(JsonElement root, string prop, string key, string label, string skillId)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(prop, out var el) || el.ValueKind != JsonValueKind.Object) return;
            if (el.TryGetProperty("Enabled", out var en) && en.ValueKind == JsonValueKind.False) return;
            var rule = new ProficiencyRule
            {
                Key = key, Label = label, SkillId = skillId,
                ErgoPerLevel = ReadNumber(el, "ErgoMod"),
                RecoilPerLevel = ReadNumber(el, "RecoilReduction")
            };
            if (el.TryGetProperty("Weapons", out var ws) && ws.ValueKind == JsonValueKind.Array)
            {
                foreach (var w in ws.EnumerateArray())
                {
                    if (w.ValueKind != JsonValueKind.String) continue;
                    var tpl = w.GetString();
                    if (!string.IsNullOrEmpty(tpl)) rule.Weapons.Add(tpl);
                }
            }
            if (rule.Weapons.Count == 0) return;
            _rules.Add(rule);
            foreach (var tpl in rule.Weapons) _byWeapon[tpl] = rule;
        }

        private static double ReadNumber(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var v)) return 0;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
            if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ds)) return ds;
            return 0;
        }

        private static string Locate()
        {
            try
            {
                var modFolder = WorkbenchStore.ModFolder;
                if (string.IsNullOrEmpty(modFolder)) return "";
                var modsRoot = Directory.GetParent(modFolder)?.FullName;
                if (string.IsNullOrEmpty(modsRoot) || !Directory.Exists(modsRoot)) return "";
                string seDir = Path.Combine(modsRoot, "SkillsExtended");
                if (!Directory.Exists(seDir))
                {
                    seDir = Directory.GetDirectories(modsRoot)
                        .FirstOrDefault(d => string.Equals(Path.GetFileName(d), "SkillsExtended", StringComparison.OrdinalIgnoreCase));
                }
                if (string.IsNullOrEmpty(seDir)) return "";
                return Path.Combine(seDir, "Resources", "Configs", "SkillsConfig.json");
            }
            catch { return ""; }
        }
    }

    public sealed class ProfileSkills
    {
        public string ProfKey { get; set; } = "";
        public string ProfLabel { get; set; } = "";
        public string ProfSkillId { get; set; } = "";
        public int ProfLevel { get; set; }
        public double ProfErgoPerLevel { get; set; }
        public double ProfRecoilPerLevel { get; set; }
        public string WeaponSkillId { get; set; } = "";
        public int WeaponSkillLevel { get; set; }
        public bool ConfigLoaded { get; set; }
        public bool ProfileLoaded { get; set; }

        // User-confirmed in-game values for vanilla weapon skills: linear per level.
        public const double CombatRecoilPerLevel = 0.10;  // -10% recoil per level
        public const double CombatErgoPerLevel = 0.002;   // +0.2% of base ergonomics per level

        public double CombatRecoilPct => Math.Round(WeaponSkillLevel * CombatRecoilPerLevel * 100.0, 1);
        public double CombatErgoPct => Math.Round(WeaponSkillLevel * CombatErgoPerLevel * 100.0, 1);
    }

    /// <summary>Snapshot of one profile's skills, reused across all weapons in a single request.</summary>
    public sealed class ProfileSkillContext
    {
        public bool ProfileLoaded { get; private set; }
        public string ProfileId { get; private set; } = "";
        private readonly Dictionary<string, double> _progress = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        public void Load(string profileId, Dictionary<string, double> progress)
        {
            ProfileId = profileId ?? "";
            _progress.Clear();
            if (progress != null)
            {
                foreach (var kv in progress) _progress[kv.Key] = kv.Value;
            }
            ProfileLoaded = true;
        }

        public int Level(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return 0;
            if (!_progress.TryGetValue(skillId, out var p) || p <= 0) return 0;
            int lvl = (int)Math.Floor(p / 100.0);
            return Math.Max(0, Math.Min(100, lvl));
        }

        public ProfileSkills For(string weaponTpl, string classKey)
        {
            var skills = new ProfileSkills
            {
                ProfileLoaded = ProfileLoaded,
                ConfigLoaded = SkillsExtendedConfig.Loaded
            };
            var rule = SkillsExtendedConfig.Find(weaponTpl);
            if (rule != null)
            {
                skills.ProfKey = rule.Key;
                skills.ProfLabel = rule.Label;
                skills.ProfSkillId = rule.SkillId;
                skills.ProfErgoPerLevel = rule.ErgoPerLevel;
                skills.ProfRecoilPerLevel = rule.RecoilPerLevel;
                skills.ProfLevel = Level(rule.SkillId);
            }
            skills.WeaponSkillId = WeaponSkillForClass(classKey);
            skills.WeaponSkillLevel = Level(skills.WeaponSkillId);
            return skills;
        }

        public static string WeaponSkillForClass(string classKey)
        {
            switch ((classKey ?? "").ToLowerInvariant())
            {
                case "pistol": return "Pistol";
                case "revolver": return "Revolver";
                case "smg": return "SMG";
                case "assaultrifle":
                case "assaultcarbine": return "Assault";
                case "shotgun": return "Shotgun";
                case "sniperrifle": return "Sniper";
                case "marksmanrifle": return "DMR";
                case "machinegun": return "LMG";
                case "grenadelauncher": return "Launcher";
                case "melee": return "Melee";
                default: return "";
            }
        }
    }

    public static class SkillService
    {
        public static ProfileSkillContext Context(SaveServer saveServer, string profileId)
        {
            var ctx = new ProfileSkillContext();
            if (saveServer == null || string.IsNullOrEmpty(profileId) || !MongoId.IsValidMongoId(profileId)) return ctx;
            try
            {
                var profile = saveServer.GetProfile(new MongoId(profileId));
                var common = profile?.CharacterData?.PmcData?.Skills?.Common;
                if (common == null) return ctx;
                var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var s in common)
                {
                    if (s == null) continue;
                    var id = s.Id.ToString();
                    if (!string.IsNullOrEmpty(id)) map[id] = s.Progress;
                }
                ctx.Load(profileId, map);
            }
            catch (Exception ex)
            {
                WorkbenchStore.Warn("读取存档技能失败 " + profileId + "：" + ex.Message);
            }
            return ctx;
        }
    }
}
