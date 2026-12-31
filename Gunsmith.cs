using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace WeaponWorkbench
{
    /// <summary>0.0.4-alpha: numeric/part constraints of a WeaponAssembly task or a custom gunsmith request.</summary>
    public sealed class GunsmithConstraints
    {
        public double? ErgoMin { get; set; }
        public double? RecoilTotalMax { get; set; }
        public double? WeightMax { get; set; }
        public int? MagCapMin { get; set; }
        public int? MagCapMax { get; set; }
        public int? WidthMin { get; set; }
        public int? WidthMax { get; set; }
        public int? HeightMin { get; set; }
        public int? HeightMax { get; set; }
        public List<string> RequiredItems { get; set; } = new List<string>();
        public List<string> RequiredCategories { get; set; } = new List<string>();

        public bool HasFootprint => WidthMin.HasValue || WidthMax.HasValue || HeightMin.HasValue || HeightMax.HasValue;
        public bool HasMagCap => MagCapMin.HasValue || MagCapMax.HasValue;
        public bool HasAny =>
            ErgoMin.HasValue || RecoilTotalMax.HasValue || WeightMax.HasValue || HasMagCap || HasFootprint ||
            (RequiredItems != null && RequiredItems.Count > 0) || (RequiredCategories != null && RequiredCategories.Count > 0);

        public GunsmithConstraints Normalize()
        {
            return new GunsmithConstraints
            {
                ErgoMin = ErgoMin,
                RecoilTotalMax = RecoilTotalMax,
                WeightMax = WeightMax,
                MagCapMin = MagCapMin,
                MagCapMax = MagCapMax,
                WidthMin = WidthMin,
                WidthMax = WidthMax,
                HeightMin = HeightMin,
                HeightMax = HeightMax,
                RequiredItems = (RequiredItems ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                RequiredCategories = (RequiredCategories ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            };
        }
    }

    public sealed class GunsmithCheck
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Op { get; set; } = "";
        public double? Limit { get; set; }
        public double Actual { get; set; }
        public string Unit { get; set; } = "";
        public bool Pass { get; set; }
        public double Gap { get; set; }
        public double Slack { get; set; }
        public string Display { get; set; } = "";
    }

    public sealed class GunsmithTask
    {
        public string Id { get; set; } = "";
        public string QuestId { get; set; } = "";
        public string QuestName { get; set; } = "";
        public string VariantLabel { get; set; } = "";
        public int VariantIndex { get; set; }
        public int VariantCount { get; set; }
        public string WeaponTpl { get; set; } = "";
        public string WeaponName { get; set; } = "";
        public GunsmithConstraints Constraints { get; set; } = new GunsmithConstraints();
        public double DurabilityMin { get; set; }
        public double EffectiveDistanceMin { get; set; }
        public List<string> Notes { get; set; } = new List<string>();
    }

    public sealed class GunsmithSolveResult
    {
        public bool Found { get; set; }
        public bool Feasible { get; set; }
        public string Error { get; set; } = "";
        public BuildNode Tree { get; set; }
        public StatsDto Stats { get; set; }
        public List<GunsmithCheck> Checks { get; set; } = new List<GunsmithCheck>();
        public List<object> Parts { get; set; } = new List<object>();
        public string Code { get; set; } = "";
        public double Margin { get; set; }
        public int Violations { get; set; }
        public int Conflicts { get; set; }
        public bool Folded { get; set; }
    }

    public sealed class GunsmithSolveRequest
    {
        public string TaskId { get; set; } = "";
        public string WeaponTpl { get; set; } = "";
        public string ProfileId { get; set; } = "";
        public GunsmithConstraints Constraints { get; set; }
    }

    public sealed class GunsmithCheckRequest
    {
        public string TaskId { get; set; } = "";
        public string WeaponTpl { get; set; } = "";
        public BuildNode Tree { get; set; }
        public GunsmithConstraints Constraints { get; set; }
    }

    public static class Gunsmith
    {
        public const string SilencerCategory = "550aa4cd4bdc2dd8348b456c";

        // ---------- task parsing ----------

        public static void BuildTasks(WorkbenchCatalog cat, TemplateTable templates, GlobalLocaleDictionary ch, GlobalLocaleDictionary en, JsonUtil jsonUtil, Action<string> warn)
        {
            cat.GunsmithTasks.Clear();
            if (templates?.Quests == null) { warn("TemplateTable.Quests 为空，跳过枪匠任务解析"); return; }
            var rows = new List<(string questId, string questName, GunsmithTask task)>();
            foreach (var kv in templates.Quests)
            {
                var quest = kv.Value;
                if (quest == null) continue;
                string json;
                try { json = jsonUtil.Serialize(quest); }
                catch { continue; }
                if (string.IsNullOrEmpty(json)) continue;
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                string type = root.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String ? (typeEl.GetString() ?? "") : "";
                // WeaponAssembly quests plus Merchant quests (SPT data has one Merchant quest carrying a WeaponAssembly condition).
                if (!string.Equals(type, "WeaponAssembly", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(type, "Merchant", StringComparison.OrdinalIgnoreCase)) continue;
                if (!root.TryGetProperty("conditions", out var conds) || conds.ValueKind != JsonValueKind.Object) continue;
                if (!conds.TryGetProperty("AvailableForFinish", out var fin) || fin.ValueKind != JsonValueKind.Array) continue;
                var questNameKey = root.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() : "";
                var questId = root.TryGetProperty("_id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : kv.Key.ToString();
                var questName = Lookup(ch, questNameKey) ?? Lookup(en, questNameKey) ?? questNameKey ?? "枪匠任务";
                questName = Regex.Replace(questName, "<[^>]+>", "").Trim();
                var list = new List<GunsmithTask>();
                foreach (var c in fin.EnumerateArray())
                {
                    if (!c.TryGetProperty("conditionType", out var ct) || ct.ValueKind != JsonValueKind.String ||
                        !string.Equals(ct.GetString(), "WeaponAssembly", StringComparison.OrdinalIgnoreCase)) continue;
                    string weaponTpl = "";
                    if (c.TryGetProperty("target", out var tg) && tg.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in tg.EnumerateArray()) { if (t.ValueKind == JsonValueKind.String) { weaponTpl = t.GetString(); break; } }
                    }
                    if (string.IsNullOrEmpty(weaponTpl) || !cat.Items.ContainsKey(weaponTpl)) { warn("枪匠任务目标武器不存在: " + weaponTpl); continue; }
                    var task = new GunsmithTask
                    {
                        Id = c.TryGetProperty("id", out var cid) && cid.ValueKind == JsonValueKind.String ? cid.GetString() : (questId + "-" + list.Count),
                        QuestId = questId,
                        QuestName = questName,
                        WeaponTpl = weaponTpl,
                        WeaponName = cat.Items[weaponTpl].Name,
                        Constraints = ParseConstraints(c, cat)
                    };
                    task.DurabilityMin = Bound(c, "durability", out _);
                    task.EffectiveDistanceMin = Bound(c, "effectiveDistance", out _);
                    if (task.EffectiveDistanceMin > 0) task.Notes.Add("有效射程 ≥ " + task.EffectiveDistanceMin.ToString("0", CultureInfo.InvariantCulture) + "：模板无该字段，仅提示，不参与校验");
                    list.Add(task);
                }
                if (list.Count == 0) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var t = list[i];
                    t.VariantIndex = i;
                    t.VariantCount = list.Count;
                    t.VariantLabel = list.Count > 1 ? "方案 " + ((char)('A' + Math.Min(i, 25))) : "";
                    rows.Add((questId, questName, t));
                }
            }
            foreach (var r in rows) cat.GunsmithTasks.Add(r.task);
        }

        private static GunsmithConstraints ParseConstraints(JsonElement c, WorkbenchCatalog cat)
        {
            var g = new GunsmithConstraints();
            double ergo = Bound(c, "ergonomics", out var ergoOp);
            if (ergo != 0)
            {
                if (ergoOp.StartsWith("<")) { /* no tasks use an ergo cap */ }
                else g.ErgoMin = ergo;
            }
            double recoil = Bound(c, "recoil", out var recOp);
            if (recoil != 0 && (recOp.StartsWith("<") || recOp == "<=")) g.RecoilTotalMax = recoil;
            double weight = Bound(c, "weight", out var wOp);
            if (weight != 0 && wOp.StartsWith("<")) g.WeightMax = weight;
            double mag = Bound(c, "magazineCapacity", out var magOp);
            if (mag != 0)
            {
                if (magOp.StartsWith(">")) g.MagCapMin = (int)Math.Ceiling(mag);
                else if (magOp.StartsWith("<")) g.MagCapMax = (int)Math.Floor(mag);
            }
            double width = Bound(c, "width", out var wdOp);
            if (width != 0)
            {
                if (wdOp.StartsWith(">")) g.WidthMin = (int)Math.Ceiling(width);
                else if (wdOp.StartsWith("<")) g.WidthMax = (int)Math.Floor(width);
            }
            double height = Bound(c, "height", out var htOp);
            if (height != 0)
            {
                if (htOp.StartsWith(">")) g.HeightMin = (int)Math.Ceiling(height);
                else if (htOp.StartsWith("<")) g.HeightMax = (int)Math.Floor(height);
            }
            if (c.TryGetProperty("containsItems", out var ci) && ci.ValueKind == JsonValueKind.Array)
            {
                foreach (var x in ci.EnumerateArray())
                {
                    if (x.ValueKind != JsonValueKind.String) continue;
                    var tpl = x.GetString();
                    if (string.IsNullOrEmpty(tpl)) continue;
                    if (!cat.Items.ContainsKey(tpl)) continue;
                    if (!g.RequiredItems.Contains(tpl, StringComparer.OrdinalIgnoreCase)) g.RequiredItems.Add(tpl);
                }
            }
            if (c.TryGetProperty("hasItemFromCategory", out var hc) && hc.ValueKind == JsonValueKind.Array)
            {
                foreach (var x in hc.EnumerateArray())
                {
                    if (x.ValueKind != JsonValueKind.String) continue;
                    var tpl = x.GetString();
                    if (string.IsNullOrEmpty(tpl)) continue;
                    if (!g.RequiredCategories.Contains(tpl, StringComparer.OrdinalIgnoreCase)) g.RequiredCategories.Add(tpl);
                }
            }
            return g;
        }

        private static double Bound(JsonElement c, string name, out string op)
        {
            op = ">=";
            if (c.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("compareMethod", out var m) && m.ValueKind == JsonValueKind.String) op = m.GetString() ?? ">=";
                if (el.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
            }
            return 0;
        }

        public static string CategoryLabel(WorkbenchCatalog cat, string catTpl, GlobalLocaleDictionary ch = null)
        {
            if (cat != null && cat.Items.TryGetValue(catTpl ?? "", out var it)) return it.Name;
            var loc = Lookup(ch, (catTpl ?? "") + " Name");
            if (!string.IsNullOrEmpty(loc)) return loc;
            return catTpl switch
            {
                SilencerCategory => "消音器",
                "55818b164bdc2ddc698b456c" => "战术组合设备",
                "55818af64bdc2d5b648b4570" => "前握把",
                _ => catTpl ?? ""
            };
        }

        private static string Lookup(GlobalLocaleDictionary dict, string key)
        {
            if (dict != null && !string.IsNullOrEmpty(key) && dict.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
            return null;
        }

        // ---------- checks ----------

        public static List<GunsmithCheck> Check(WorkbenchCatalog cat, BuildNode tree, GunsmithConstraints raw)
        {
            var c = (raw ?? new GunsmithConstraints()).Normalize();
            var stats = BuildLogic.Stats(cat, tree);
            return Check(cat, tree, c, stats);
        }

        public static List<GunsmithCheck> Check(WorkbenchCatalog cat, BuildNode tree, GunsmithConstraints c, StatsDto stats)
        {
            var list = new List<GunsmithCheck>();
            void Num(string key, string label, string op, double limit, double actual, string unit, int digits, double scale)
            {
                bool pass = op == ">=" ? actual + 1e-9 >= limit : actual - 1e-9 <= limit;
                double gap = pass ? 0 : (op == ">=" ? limit - actual : actual - limit);
                double slack = pass ? (op == ">=" ? actual - limit : limit - actual) / scale : 0;
                list.Add(new GunsmithCheck
                {
                    Key = key, Label = label, Op = op, Limit = limit, Actual = Math.Round(actual, digits),
                    Unit = unit, Pass = pass, Gap = Math.Round(gap, digits), Slack = Math.Round(slack, 3),
                    Display = label + " " + op + " " + limit.ToString("0.##", CultureInfo.InvariantCulture) + unit +
                              "（当前 " + actual.ToString("0." + new string('0', digits), CultureInfo.InvariantCulture) + unit + "）"
                });
            }
            if (c.ErgoMin.HasValue) Num("ergo", "人机工效", ">=", c.ErgoMin.Value, stats.Ergo, "", 2, 10);
            if (c.RecoilTotalMax.HasValue) Num("recoil", "总后坐力(垂直+水平)", "<=", c.RecoilTotalMax.Value, stats.RecoilTotal, "", 0, 50);
            if (c.WeightMax.HasValue) Num("weight", "重量", "<=", c.WeightMax.Value, stats.Weight, " kg", 3, 0.5);
            if (c.MagCapMin.HasValue) Num("magMin", "弹匣容量", ">=", c.MagCapMin.Value, stats.MagCapacity, " 发", 0, 10);
            if (c.MagCapMax.HasValue) Num("magMax", "弹匣容量", "<=", c.MagCapMax.Value, stats.MagCapacity, " 发", 0, 10);
            if (c.WidthMin.HasValue) Num("widthMin", "宽度占格", ">=", c.WidthMin.Value, stats.Width, " 格", 0, 1);
            if (c.WidthMax.HasValue) Num("widthMax", "宽度占格", "<=", c.WidthMax.Value, stats.Width, " 格", 0, 1);
            if (c.HeightMin.HasValue) Num("heightMin", "高度占格", ">=", c.HeightMin.Value, stats.Height, " 格", 0, 1);
            if (c.HeightMax.HasValue) Num("heightMax", "高度占格", "<=", c.HeightMax.Value, stats.Height, " 格", 0, 1);
            foreach (var tpl in c.RequiredItems)
            {
                bool present = BuildLogic.HasItem(tree, tpl);
                var name = cat.Items.TryGetValue(tpl, out var it) ? it.Name : tpl;
                list.Add(new GunsmithCheck
                {
                    Key = "item:" + tpl, Label = "必装：" + name, Op = "必装", Limit = 1, Actual = present ? 1 : 0,
                    Pass = present, Gap = present ? 0 : 1, Slack = present ? 0.2 : 0,
                    Display = "必装：" + name + (present ? "（已安装）" : "（未安装）")
                });
            }
            foreach (var catTpl in c.RequiredCategories)
            {
                bool present = BuildLogic.HasCategory(cat, tree, catTpl);
                var name = CategoryLabel(cat, catTpl);
                list.Add(new GunsmithCheck
                {
                    Key = "cat:" + catTpl, Label = "必装类别：" + name, Op = "类别", Limit = 1, Actual = present ? 1 : 0,
                    Pass = present, Gap = present ? 0 : 1, Slack = present ? 0.2 : 0,
                    Display = "必装类别：" + name + (present ? "（已安装）" : "（未安装）")
                });
            }
            return list;
        }

        public static bool AllPass(List<GunsmithCheck> checks) => checks != null && checks.All(x => x.Pass);

        public static double MarginOf(List<GunsmithCheck> checks)
        {
            if (checks == null) return 0;
            double m = double.MaxValue;
            foreach (var c in checks)
            {
                if (c.Key == "ergo" || c.Key == "recoil" || c.Key == "weight" || c.Key.StartsWith("mag") ||
                    c.Key.StartsWith("width") || c.Key.StartsWith("height"))
                    m = Math.Min(m, Math.Max(0, Math.Min(3, c.Slack)));
            }
            return m == double.MaxValue ? 1 : m;
        }

        public static bool RequiresSilencer(GunsmithConstraints c)
        {
            if (c == null) return false;
            if (c.RequiredCategories != null && c.RequiredCategories.Contains(SilencerCategory, StringComparer.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ---------- solver ----------

        private sealed class Goal
        {
            public enum Kind { Required, Tpl, Category, Magazine }
            public Kind Type;
            public SlotRef Slot;
            public string Target = "";
            public int MinMag;
        }

        private sealed class GState
        {
            public BuildNode Tree;
            public string Key = "";
            public StatsDto Stats;
            public List<GunsmithCheck> Checks;
            public int Violations;
            public int MissingRequired;
            public bool Structural;
            public bool Feasible;
            public double Margin;
            public double Score;
            public int Conflicts;
        }

        private sealed class Solver
        {
            private readonly WorkbenchCatalog _cat;
            private readonly string _weaponTpl;
            private readonly GunsmithConstraints _c;
            private readonly int _beamWidth;
            private readonly int _localBeam;
            private readonly int _rounds;
            private readonly HashSet<string> _requiredSet;
            private readonly Dictionary<string, bool> _reachTpl = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, bool> _reachCat = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _requiredCategories;
            // 0.0.4-alpha: symmetric conflict map + parts that cannot coexist with a required item.
            private readonly Dictionary<string, HashSet<string>> _conflictsOf = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _blockedByRequired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public Solver(WorkbenchCatalog cat, string weaponTpl, GunsmithConstraints c, int beamWidth, int localBeam, int rounds)
            {
                _cat = cat; _weaponTpl = weaponTpl; _c = c; _beamWidth = beamWidth; _localBeam = localBeam; _rounds = rounds;
                _requiredSet = new HashSet<string>(c.RequiredItems ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                _requiredCategories = new HashSet<string>(c.RequiredCategories ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                foreach (var kv in cat.Items)
                {
                    foreach (var conf in kv.Value.Conflicts)
                    {
                        if (string.IsNullOrEmpty(conf)) continue;
                        if (!_conflictsOf.TryGetValue(kv.Key, out var a)) _conflictsOf[kv.Key] = a = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        a.Add(conf);
                        if (!_conflictsOf.TryGetValue(conf, out var b)) _conflictsOf[conf] = b = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        b.Add(kv.Key);
                    }
                }
                foreach (var req in _requiredSet)
                {
                    if (_conflictsOf.TryGetValue(req, out var confs)) _blockedByRequired.UnionWith(confs);
                }
                _blockedByRequired.ExceptWith(_requiredSet);
            }

            private bool IsRequiredTpl(string tpl) => !string.IsNullOrEmpty(tpl) && _requiredSet.Contains(tpl);

            private bool ConflictsWith(string tpl, HashSet<string> installed)
            {
                return _conflictsOf.TryGetValue(tpl ?? "", out var confs) && confs.Overlaps(installed);
            }

            /// <summary>Installed attachment tpls outside the slot being replaced (that subtree is discarded).</summary>
            private HashSet<string> InstalledExcluding(BuildNode tree, List<string> path, string slotName)
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (tree == null) return set;
                void Visit(BuildNode node)
                {
                    if (node == null) return;
                    set.Add(node.Tpl);
                    foreach (var kv in node.Mods) Visit(kv.Value);
                }
                BuildNode cur = tree;
                if (path != null)
                {
                    foreach (var step in path)
                    {
                        if (cur == null || cur.Mods == null || !cur.Mods.TryGetValue(step, out var next)) return set;
                        cur = next;
                    }
                }
                set.Add(cur.Tpl);
                foreach (var kv in cur.Mods)
                {
                    if (string.Equals(kv.Key, slotName, StringComparison.OrdinalIgnoreCase)) continue;
                    Visit(kv.Value);
                }
                return set;
            }

            private SlotRef Make(List<string> path, BuildNode node, SlotDef slot, BuildNode current)
            {
                return new SlotRef { Path = new List<string>(path), Parent = node, Slot = slot, Current = current };
            }

            private bool SlotAcceptsTplDirect(SlotDef slot, string target)
            {
                if (slot == null || string.IsNullOrEmpty(target)) return false;
                if (slot.Excluded.Contains(target)) return false;
                if (!slot.Allowed.Contains(target, StringComparer.OrdinalIgnoreCase)) return false;
                if (!_cat.Items.TryGetValue(target, out var item)) return false;
                if (item.ClassKey.Length > 0) return false;
                if (item.Suspicious && !IsRequiredTpl(target)) return false;
                return true;
            }

            private bool SlotHasDirectCategory(SlotDef slot, string catTpl)
            {
                foreach (var child in BuildLogic.SlotCandidates(_cat, slot))
                    if (BuildLogic.IsCategoryItem(_cat, child.Tpl, catTpl)) return true;
                return false;
            }

            private bool SlotHasMagCandidate(SlotDef slot, int min)
            {
                if (slot == null || !slot.Name.StartsWith("mod_magazine", StringComparison.OrdinalIgnoreCase)) return false;
                foreach (var child in BuildLogic.SlotCandidates(_cat, slot))
                    if (child.MagCapacity >= min) return true;
                return false;
            }

            private bool CanReachTpl(string tpl, string target, HashSet<string> visiting)
            {
                if (string.IsNullOrEmpty(tpl) || !_cat.Items.TryGetValue(tpl, out var item)) return false;
                if (string.Equals(tpl, target, StringComparison.OrdinalIgnoreCase)) return true;
                var key = tpl + "|" + target;
                if (_reachTpl.TryGetValue(key, out var cached)) return cached;
                bool topLevel = visiting.Count == 0;
                if (!visiting.Add(tpl)) return false;
                bool found = false;
                foreach (var slot in item.Slots)
                {
                    if (SlotAcceptsTplDirect(slot, target)) { found = true; break; }
                    foreach (var child in BuildLogic.SlotCandidates(_cat, slot))
                    {
                        if (string.Equals(child.Tpl, target, StringComparison.OrdinalIgnoreCase) ||
                            CanReachTpl(child.Tpl, target, visiting)) { found = true; break; }
                    }
                    if (found) break;
                }
                visiting.Remove(tpl);
                // Only cache cycle-free results (computed from an empty visiting set); a nested false may be
                // caused by the cycle guard and would poison later lookups.
                if (topLevel) _reachTpl[key] = found;
                return found;
            }

            private bool SlotCanReachTpl(SlotDef slot, string target)
            {
                foreach (var child in BuildLogic.SlotCandidates(_cat, slot))
                {
                    if (string.Equals(child.Tpl, target, StringComparison.OrdinalIgnoreCase)) return true;
                    if (CanReachTpl(child.Tpl, target, new HashSet<string>(StringComparer.OrdinalIgnoreCase))) return true;
                }
                return false;
            }

            private bool CanReachCategory(string tpl, string catTpl, HashSet<string> visiting)
            {
                if (string.IsNullOrEmpty(tpl) || !_cat.Items.TryGetValue(tpl, out var item)) return false;
                if (BuildLogic.IsCategoryItem(_cat, tpl, catTpl)) return true;
                var key = tpl + "|" + catTpl;
                if (_reachCat.TryGetValue(key, out var cached)) return cached;
                bool topLevel = visiting.Count == 0;
                if (!visiting.Add(tpl)) return false;
                bool found = false;
                foreach (var slot in item.Slots)
                {
                    if (SlotHasDirectCategory(slot, catTpl)) { found = true; break; }
                    foreach (var child in BuildLogic.SlotCandidates(_cat, slot))
                    {
                        if (CanReachCategory(child.Tpl, catTpl, visiting)) { found = true; break; }
                    }
                    if (found) break;
                }
                visiting.Remove(tpl);
                if (topLevel) _reachCat[key] = found;
                return found;
            }

            private bool SlotCanReachCategory(SlotDef slot, string catTpl)
            {
                foreach (var child in BuildLogic.SlotCandidates(_cat, slot))
                    if (CanReachCategory(child.Tpl, catTpl, new HashSet<string>(StringComparer.OrdinalIgnoreCase))) return true;
                return false;
            }

            private SlotRef FirstUnfilledRequired(BuildNode root)
            {
                SlotRef Find(BuildNode node, List<string> path)
                {
                    if (node == null || !_cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return null;
                    foreach (var slot in item.Slots)
                    {
                        if (!slot.Required) continue;
                        if (!node.Mods.ContainsKey(slot.Name))
                            return new SlotRef { Path = new List<string>(path), Parent = node, Slot = slot, Current = null };
                    }
                    foreach (var slot in item.Slots)
                    {
                        if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null) continue;
                        path.Add(slot.Name);
                        var found = Find(child, path);
                        path.RemoveAt(path.Count - 1);
                        if (found != null) return found;
                    }
                    return null;
                }
                return Find(root, new List<string>());
            }

            private bool ContainsRequired(BuildNode node)
            {
                if (node == null) return false;
                if (IsRequiredTpl(node.Tpl)) return true;
                foreach (var kv in node.Mods) if (ContainsRequired(kv.Value)) return true;
                return false;
            }

            /// <summary>True when every required item inside the subtree can live under target (or is target).</summary>
            private bool CanHostRequiredFrom(string target, BuildNode node)
            {
                if (node == null) return true;
                if (IsRequiredTpl(node.Tpl) && !string.Equals(node.Tpl, target, StringComparison.OrdinalIgnoreCase) &&
                    !CanReachTpl(target, node.Tpl, new HashSet<string>(StringComparer.OrdinalIgnoreCase))) return false;
                foreach (var kv in node.Mods) if (!CanHostRequiredFrom(target, kv.Value)) return false;
                return true;
            }

            private SlotRef FindTplGoal(BuildNode node, List<string> path, string target)
            {
                if (node == null || !_cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return null;
                foreach (var slot in item.Slots)
                {
                    if (!SlotAcceptsTplDirect(slot, target)) continue;
                    if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null)
                        return Make(path, node, slot, null);
                }
                foreach (var slot in item.Slots)
                {
                    if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null) continue;
                    if (string.Equals(child.Tpl, target, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!CanReachTpl(child.Tpl, target, new HashSet<string>(StringComparer.OrdinalIgnoreCase))) continue;
                    path.Add(slot.Name);
                    var deeper = FindTplGoal(child, path, target);
                    path.RemoveAt(path.Count - 1);
                    if (deeper != null) return deeper;
                }
                foreach (var slot in item.Slots)
                {
                    if (!SlotAcceptsTplDirect(slot, target)) continue;
                    if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null) continue;
                    // Replacing a part that carries required items is allowed only when the new item can host them
                    // (e.g. Aimpoint spacer under Micro T1); the displaced items are re-installed next step.
                    if (ContainsRequired(child) && !CanHostRequiredFrom(target, child)) continue;
                    return Make(path, node, slot, child);
                }
                foreach (var slot in item.Slots)
                {
                    node.Mods.TryGetValue(slot.Name, out var child);
                    if (child != null && string.Equals(child.Tpl, target, StringComparison.OrdinalIgnoreCase)) continue;
                    // Never displace a subtree carrying required items that the target cannot host (prevents A/B oscillation).
                    if (child != null && ContainsRequired(child) && !CanHostRequiredFrom(target, child)) continue;
                    if (SlotAcceptsTplDirect(slot, target)) continue;
                    if (SlotCanReachTpl(slot, target)) return Make(path, node, slot, child);
                }
                return null;
            }

            private SlotRef FindCategoryGoal(BuildNode node, List<string> path, string catTpl)
            {
                if (node == null || !_cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return null;
                foreach (var slot in item.Slots)
                {
                    if (!SlotHasDirectCategory(slot, catTpl)) continue;
                    if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null)
                        return Make(path, node, slot, null);
                }
                foreach (var slot in item.Slots)
                {
                    if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null) continue;
                    if (BuildLogic.IsCategoryItem(_cat, child.Tpl, catTpl)) continue;
                    if (!CanReachCategory(child.Tpl, catTpl, new HashSet<string>(StringComparer.OrdinalIgnoreCase))) continue;
                    path.Add(slot.Name);
                    var deeper = FindCategoryGoal(child, path, catTpl);
                    path.RemoveAt(path.Count - 1);
                    if (deeper != null) return deeper;
                }
                foreach (var slot in item.Slots)
                {
                    if (!SlotHasDirectCategory(slot, catTpl)) continue;
                    if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null) continue;
                    if (BuildLogic.IsCategoryItem(_cat, child.Tpl, catTpl)) continue;
                    if (IsRequiredTpl(child.Tpl)) continue;
                    return Make(path, node, slot, child);
                }
                foreach (var slot in item.Slots)
                {
                    node.Mods.TryGetValue(slot.Name, out var child);
                    if (child != null && BuildLogic.IsCategoryItem(_cat, child.Tpl, catTpl)) continue;
                    if (SlotHasDirectCategory(slot, catTpl)) continue;
                    if (SlotCanReachCategory(slot, catTpl)) return Make(path, node, slot, child);
                }
                return null;
            }

            private SlotRef FindMagGoal(BuildNode node, List<string> path, int min)
            {
                if (node == null || !_cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return null;
                foreach (var slot in item.Slots)
                {
                    if (!SlotHasMagCandidate(slot, min)) continue;
                    node.Mods.TryGetValue(slot.Name, out var child);
                    if (child == null || (!IsRequiredTpl(child.Tpl) && _cat.Items.TryGetValue(child.Tpl, out var ci) && ci.MagCapacity < min))
                        return Make(path, node, slot, child);
                }
                foreach (var slot in item.Slots)
                {
                    if (!node.Mods.TryGetValue(slot.Name, out var child) || child == null) continue;
                    path.Add(slot.Name);
                    var deeper = FindMagGoal(child, path, min);
                    path.RemoveAt(path.Count - 1);
                    if (deeper != null) return deeper;
                }
                return null;
            }

            private List<Goal> NextGoals(BuildNode tree)
            {
                var goals = new List<Goal>();
                var required = FirstUnfilledRequired(tree);
                if (required != null)
                {
                    goals.Add(new Goal { Type = Goal.Kind.Required, Slot = required });
                    return goals;
                }
                // Offer up to 3 pending required items so the beam can try different orders (deep nested
                // optics need the outer spacer/rail installed before the inner sight can be placed).
                foreach (var tpl in _c.RequiredItems)
                {
                    if (BuildLogic.HasItem(tree, tpl)) continue;
                    var g = FindTplGoal(tree, new List<string>(), tpl);
                    if (g != null) goals.Add(new Goal { Type = Goal.Kind.Tpl, Slot = g, Target = tpl });
                    if (goals.Count >= 3) break;
                }
                if (goals.Count > 0) return goals;
                foreach (var catTpl in _c.RequiredCategories)
                {
                    if (BuildLogic.HasCategory(_cat, tree, catTpl)) continue;
                    var g = FindCategoryGoal(tree, new List<string>(), catTpl);
                    if (g != null) goals.Add(new Goal { Type = Goal.Kind.Category, Slot = g, Target = catTpl });
                }
                if (goals.Count > 0) return goals;
                if (_c.MagCapMin.HasValue)
                {
                    int cur = BuildLogic.MagCapacityOf(_cat, tree);
                    if (cur < _c.MagCapMin.Value)
                    {
                        var g = FindMagGoal(tree, new List<string>(), _c.MagCapMin.Value);
                        if (g != null) goals.Add(new Goal { Type = Goal.Kind.Magazine, Slot = g, MinMag = _c.MagCapMin.Value });
                    }
                }
                return goals;
            }

            private GState Evaluate(BuildNode tree)
            {
                var stats = BuildLogic.Stats(_cat, tree);
                var v = BuildLogic.Validate(_cat, tree, _weaponTpl, new OptionsDto(), false);
                int conflicts = v.ConflictErrors.Count;
                // Conflicts are recoverable by swapping parts; only structural errors reject the state.
                if (v.Errors.Count > conflicts) return null;
                var checks = Check(_cat, tree, _c, stats);
                int violations = checks.Count(x => !x.Pass) + conflicts;
                bool feasible = violations == 0 && v.MissingRequired.Count == 0;
                // Conflicts are recoverable but should never beat a conflict-free near miss.
                double violationScore = conflicts * 3.0;
                foreach (var ck in checks)
                {
                    if (ck.Pass) continue;
                    double scale = ck.Key == "ergo" ? 10 : ck.Key == "recoil" ? 50 : ck.Key == "weight" ? 0.5 : ck.Key.StartsWith("mag") ? 10 : 1;
                    violationScore += ck.Gap / scale;
                }
                double margin = feasible ? MarginOf(checks) : 0;
                double score = feasible
                    ? 1000.0 + margin * 10.0 - BuildLogic.CountNodes(tree) * 0.001
                    : -violations * 100.0 - violationScore * 10.0 - v.MissingRequired.Count * 5.0;
                return new GState
                {
                    Tree = tree, Key = BuildLogic.Key(tree), Stats = stats, Checks = checks,
                    Violations = violations, Conflicts = conflicts, MissingRequired = v.MissingRequired.Count,
                    Structural = v.MissingRequired.Count == 0, Feasible = feasible, Margin = margin, Score = score
                };
            }

            private List<(CatalogItem item, double h)> OrderedCandidates(SlotDef slot, string currentTpl, Goal goal, int take, BuildNode tree = null, List<string> path = null)
            {
                var list = new List<(CatalogItem item, double h)>();
                bool directTpl = goal != null && goal.Type == Goal.Kind.Tpl && SlotAcceptsTplDirect(slot, goal.Target);
                bool directCat = goal != null && goal.Type == Goal.Kind.Category && SlotHasDirectCategory(slot, goal.Target);
                HashSet<string> installed = tree != null ? InstalledExcluding(tree, path, slot.Name) : null;
                foreach (var it in BuildLogic.SlotCandidates(_cat, slot))
                {
                    if (string.Equals(it.Tpl, currentTpl, StringComparison.OrdinalIgnoreCase)) continue;
                    // Explicit task items bypass the suspicious filter; blocked only if they clash with a required item.
                    if (_blockedByRequired.Contains(it.Tpl) && !IsRequiredTpl(it.Tpl)) continue;
                    if (installed != null && ConflictsWith(it.Tpl, installed)) continue;
                    if (goal != null)
                    {
                        switch (goal.Type)
                        {
                            case Goal.Kind.Tpl:
                                if (directTpl) { if (!string.Equals(it.Tpl, goal.Target, StringComparison.OrdinalIgnoreCase)) continue; }
                                else if (!string.Equals(it.Tpl, goal.Target, StringComparison.OrdinalIgnoreCase) &&
                                         !CanReachTpl(it.Tpl, goal.Target, new HashSet<string>(StringComparer.OrdinalIgnoreCase))) continue;
                                break;
                            case Goal.Kind.Category:
                                if (directCat) { if (!BuildLogic.IsCategoryItem(_cat, it.Tpl, goal.Target)) continue; }
                                else if (!CanReachCategory(it.Tpl, goal.Target, new HashSet<string>(StringComparer.OrdinalIgnoreCase))) continue;
                                break;
                            case Goal.Kind.Magazine:
                                if (it.MagCapacity < goal.MinMag) continue;
                                break;
                        }
                    }
                    double h = Heuristic(it, slot);
                    list.Add((it, h));
                }
                return list.OrderByDescending(x => x.h).Take(take).ToList();
            }

            private double Heuristic(CatalogItem it, SlotDef slot)
            {
                double s = 0;
                if (_c.ErgoMin.HasValue) s += it.Ergo * 0.5;
                if (_c.RecoilTotalMax.HasValue) s += -it.Recoil * 0.3;
                if (_c.WeightMax.HasValue) s += -it.Weight * 10;
                if (_c.MagCapMin.HasValue && slot != null && slot.Name.StartsWith("mod_magazine", StringComparison.OrdinalIgnoreCase))
                    s += Math.Min(it.MagCapacity, _c.MagCapMin.Value) * 0.6;
                if (_c.HasFootprint) s -= (it.ExtraSizeLeft + it.ExtraSizeRight + it.ExtraSizeUp + it.ExtraSizeDown) * 2.0;
                if (IsRequiredTpl(it.Tpl)) s += 50;
                if (_requiredCategories.Any(ct => BuildLogic.IsCategoryItem(_cat, it.Tpl, ct))) s += 10;
                s += it.Slots.Count * 0.15;
                return s;
            }

            public GState Run(bool folded)
            {
                var baseline = _cat.Baseline.TryGetValue(_weaponTpl, out var b) ? b.Clone() : new BuildNode(_weaponTpl);
                baseline.Folded = folded;
                var start = Evaluate(baseline);
                if (start == null) return null;

                var beam = new List<GState> { start };
                for (int step = 0; step < 128; step++)
                {
                    var next = new Dictionary<string, GState>(StringComparer.Ordinal);
                    bool anyGoal = false;
                    foreach (var state in beam)
                    {
                        var goals = NextGoals(state.Tree);
                        if (goals.Count == 0) { next[state.Key] = state; continue; }
                        anyGoal = true;
                        for (int gi = 0; gi < goals.Count; gi++)
                        {
                            var goal = goals[gi];
                            var slotRef = goal.Slot;
                            var curTpl = slotRef.Current?.Tpl;
                            // Primary goal gets the full candidate list; alternative goal orders are narrower to bound branching.
                            var cands = OrderedCandidates(slotRef.Slot, curTpl, goal, gi == 0 ? 12 : 6, state.Tree, slotRef.Path);
                            foreach (var cand in cands)
                            {
                                var trial = BuildLogic.SetAt(state.Tree, slotRef.Path, slotRef.Slot.Name, new BuildNode(cand.item.Tpl));
                                if (trial == null) continue;
                                var eval = Evaluate(trial);
                                if (eval == null) continue;
                                if (next.TryGetValue(eval.Key, out var old) && old.Score >= eval.Score) continue;
                                next[eval.Key] = eval;
                            }
                        }
                    }
                    if (!anyGoal || next.Count == 0) break;
                    beam = next.Values.OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).Take(_beamWidth).ToList();
                    if (beam.All(x => NextGoals(x.Tree).Count == 0)) break;
                }

                var pool = beam.Where(x => x.Structural).OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).Take(_localBeam).ToList();
                if (pool.Count == 0) return null;
                var best = pool[0];

                for (int round = 0; round < _rounds; round++)
                {
                    var next = new Dictionary<string, GState>(StringComparer.Ordinal);
                    foreach (var state in pool)
                    {
                        foreach (var slotRef in BuildLogic.Slots(_cat, state.Tree))
                        {
                            var curTpl = slotRef.Current?.Tpl;
                            if (curTpl != null && IsRequiredTpl(curTpl)) continue;
                            if (slotRef.Current != null && !slotRef.Slot.Required)
                            {
                                var trial = BuildLogic.SetAt(state.Tree, slotRef.Path, slotRef.Slot.Name, null);
                                if (trial != null)
                                {
                                    var eval = Evaluate(trial);
                                    if (eval != null && (!next.TryGetValue(eval.Key, out var old) || old.Score < eval.Score)) next[eval.Key] = eval;
                                }
                            }
                            foreach (var cand in OrderedCandidates(slotRef.Slot, curTpl, null, 5, state.Tree, slotRef.Path))
                            {
                                if (cand.item.Tpl == curTpl) continue;
                                var trial = BuildLogic.SetAt(state.Tree, slotRef.Path, slotRef.Slot.Name, new BuildNode(cand.item.Tpl));
                                if (trial == null) continue;
                                var eval = Evaluate(trial);
                                if (eval == null) continue;
                                if (next.TryGetValue(eval.Key, out var old) && old.Score >= eval.Score) continue;
                                next[eval.Key] = eval;
                            }
                        }
                    }
                    if (next.Count == 0) break;
                    pool = next.Values.OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).Take(_localBeam).ToList();
                    if (pool[0].Score > best.Score + 1e-9) best = pool[0];
                }
                return best;
            }
        }

        public static GunsmithSolveResult Solve(WorkbenchCatalog cat, string weaponTpl, GunsmithConstraints raw, bool wideFallback = true)
        {
            var res = new GunsmithSolveResult();
            if (cat == null || string.IsNullOrEmpty(weaponTpl) || !cat.Items.TryGetValue(weaponTpl, out var root))
            {
                res.Error = "武器不存在";
                return res;
            }
            var c = (raw ?? new GunsmithConstraints()).Normalize();
            if (!c.HasAny) { res.Error = "至少需要一项条件"; return res; }

            GState best = null;
            var attempts = new List<(int beam, int local, int rounds)> { (48, 10, 8) };
            if (wideFallback) attempts.Add((64, 16, 10));
            bool foldable = root.Foldable && !string.IsNullOrEmpty(root.FoldedSlot);
            var foldedModes = new List<bool> { false };
            if (c.HasFootprint && foldable) foldedModes.Add(true);

            foreach (var attempt in attempts)
            {
                foreach (var folded in foldedModes)
                {
                    try
                    {
                        var solver = new Solver(cat, weaponTpl, c, attempt.beam, attempt.local, attempt.rounds);
                        var r = solver.Run(folded);
                        if (r == null) continue;
                        if (best == null || Better(r, best)) best = r;
                    }
                    catch { }
                }
                if (best != null && best.Feasible) break;
            }

            if (best == null)
            {
                res.Error = "该武器无法完成必需槽位或必装配件组合";
                return res;
            }
            res.Found = true;
            res.Feasible = best.Feasible;
            res.Tree = best.Tree;
            res.Stats = best.Stats;
            res.Checks = best.Checks;
            res.Violations = best.Violations;
            res.Conflicts = best.Conflicts;
            res.Margin = Math.Round(best.Margin, 3);
            res.Folded = best.Tree.Folded;
            res.Parts = BuildLogic.Parts(cat, best.Tree);
            try { res.Code = WeaponCodec.Encode(cat, best.Tree); } catch { }
            return res;
        }

        private static bool Better(GState a, GState b)
        {
            if (a.Feasible != b.Feasible) return a.Feasible;
            if (!a.Feasible && a.Violations != b.Violations) return a.Violations < b.Violations;
            if (Math.Abs(a.Margin - b.Margin) > 1e-9) return a.Margin > b.Margin;
            return a.Score > b.Score;
        }
    }
}
