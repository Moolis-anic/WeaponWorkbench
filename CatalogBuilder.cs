using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;

namespace WeaponWorkbench
{
    public static class CatalogBuilder
    {
        private sealed class RawItem
        {
            public string Id;
            public string Type;
            public string ParentId;
            public string RawName;
            public string Name;
            public string ShortZh;
            public string ShortEn;
            public JsonElement Props;
            public bool HasProps;
        }

        public static WorkbenchCatalog Build(TemplateTable templates, LocaleTable locales, GlobalTable globals, JsonUtil jsonUtil, Action<string> warn)
        {
            var catalog = new WorkbenchCatalog();
            var ch = GetLocale(locales, "ch");
            var en = GetLocale(locales, "en");
            var raw = new Dictionary<string, RawItem>(StringComparer.OrdinalIgnoreCase);
            var allNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var allParents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in templates.Items)
            {
                var id = kv.Key.ToString();
                var ti = kv.Value;
                if (ti == null) continue;
                string json;
                try { json = jsonUtil.Serialize(ti); }
                catch { continue; }
                if (string.IsNullOrEmpty(json)) continue;
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement.Clone();
                var type = GetString(root, "_type");
                allNames[id] = GetString(root, "_name") ?? "";
                allParents[id] = GetString(root, "_parent") ?? "";
                if (!string.IsNullOrEmpty(type) && !string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase)) continue;
                if (!root.TryGetProperty("_props", out var props) || props.ValueKind != JsonValueKind.Object) continue;

                var r = new RawItem
                {
                    Id = id,
                    Type = type,
                    ParentId = GetString(root, "_parent"),
                    RawName = GetString(root, "_name"),
                    Props = props,
                    HasProps = true
                };
                r.Name = Lookup(ch, id + " Name") ?? Lookup(en, id + " Name") ?? GetString(props, "Name") ?? r.RawName ?? id;
                r.ShortZh = Lookup(ch, id + " ShortName") ?? r.Name;
                r.ShortEn = Lookup(en, id + " ShortName") ?? GetString(props, "ShortName") ?? r.RawName ?? id;
                raw[id] = r;
            }

            foreach (var r in raw.Values)
            {
                var item = new CatalogItem
                {
                    Tpl = r.Id,
                    Name = r.Name,
                    ShortName = r.ShortZh,
                    EnShortName = r.ShortEn,
                    ClassKey = GetString(r.Props, "weapClass") ?? "",
                    Caliber = GetString(r.Props, "ammoCaliber") ?? "",
                    Weight = GetDouble(r.Props, "Weight"),
                    Ergo = GetDouble(r.Props, "Ergonomics"),
                    Recoil = GetDouble(r.Props, "Recoil"),
                    Accuracy = GetDouble(r.Props, "Accuracy"),
                    Coi = GetDouble(r.Props, "CenterOfImpact"),
                    RecoilUp = GetDouble(r.Props, "RecoilForceUp"),
                    RecoilBack = GetDouble(r.Props, "RecoilForceBack"),
                    Rpm = GetDouble(r.Props, "bFirerate"),
                    Velocity = GetDouble(r.Props, "Velocity"),
                    InitialSpeed = GetDouble(r.Props, "InitialSpeed"),
                    Loudness = GetDouble(r.Props, "Loudness"),
                    DefaultAmmo = GetString(r.Props, "defAmmo") ?? "",
                    FireModes = GetStringArray(r.Props, "weapFireType"),
                    IsSilencer = GetBool(r.Props, "IsSilencer") || IsSilencerByParent(r.Id, allNames, allParents),
                    // 0.0.4-alpha: gunsmith task data (magazine capacity, footprint, folding).
                    MagCapacity = GetInt(r.Props, "Cartridges", 0, "_max_count"),
                    Width = GetDouble(r.Props, "Width"),
                    Height = GetDouble(r.Props, "Height"),
                    ExtraSizeLeft = GetDouble(r.Props, "ExtraSizeLeft"),
                    ExtraSizeRight = GetDouble(r.Props, "ExtraSizeRight"),
                    ExtraSizeUp = GetDouble(r.Props, "ExtraSizeUp"),
                    ExtraSizeDown = GetDouble(r.Props, "ExtraSizeDown"),
                    ExtraSizeForceAdd = GetBool(r.Props, "ExtraSizeForceAdd"),
                    FoldedSlot = GetString(r.Props, "FoldedSlot") ?? "",
                    Foldable = GetBool(r.Props, "Foldable"),
                    SizeReduceRight = GetDouble(r.Props, "SizeReduceRight")
                };
                // Some outfit/cheat mods add joke attachments with negative weight or absurd modifiers.
                // Keep them out of automatic generation; manual editing still sees them.
                // 0.0.4-alpha: thresholds above every legitimate vanilla part (ergo -45..40, recoil -35..0,
                // accuracy -5..10, weight >= 0.002); the old "power density" rule wrongly flagged light stocks.
                item.Suspicious = item.Weight < 0.001 || Math.Abs(item.Ergo) > 60 ||
                                  Math.Abs(item.Recoil) > 50 || Math.Abs(item.Accuracy) > 25;
                if (r.Props.TryGetProperty("Slots", out var slots) && slots.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in slots.EnumerateArray())
                    {
                        var slotName = GetString(s, "_name");
                        if (string.IsNullOrEmpty(slotName)) continue;
                        var def = new SlotDef { Name = slotName, Required = GetBool(s, "_required") };
                        if (s.TryGetProperty("_props", out var sp) && sp.ValueKind == JsonValueKind.Object &&
                            sp.TryGetProperty("filters", out var filters) && filters.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var f in filters.EnumerateArray())
                            {
                                if (f.TryGetProperty("Filter", out var flt) && flt.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var x in flt.EnumerateArray())
                                    {
                                        var t = x.GetString();
                                        if (!string.IsNullOrEmpty(t) && !def.Allowed.Contains(t, StringComparer.OrdinalIgnoreCase)) def.Allowed.Add(t);
                                    }
                                }
                                if (f.TryGetProperty("ExcludedFilter", out var ex) && ex.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var x in ex.EnumerateArray())
                                    {
                                        var t = x.GetString();
                                        if (!string.IsNullOrEmpty(t)) def.Excluded.Add(t);
                                    }
                                }
                            }
                        }
                        item.Slots.Add(def);
                    }
                }
                if (r.Props.TryGetProperty("ConflictingItems", out var conflicts) && conflicts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var x in conflicts.EnumerateArray())
                    {
                        var t = x.GetString();
                        if (!string.IsNullOrEmpty(t)) item.Conflicts.Add(t);
                    }
                }
                catalog.Items[r.Id] = item;
            }

            // 0.0.4-alpha: full parent chains (including category nodes that are not CatalogItems).
            // Must run after allParents is fully populated; walking inside the first loop broke on
            // forward references (dictionary order) and could leave only the direct parent.
            foreach (var item in catalog.Items.Values)
            {
                if (!raw.TryGetValue(item.Tpl, out var rawItem) || string.IsNullOrEmpty(rawItem.ParentId)) continue;
                var anc = rawItem.ParentId;
                var guard = 0;
                while (!string.IsNullOrEmpty(anc) && guard++ < 32 && item.Ancestors.Add(anc))
                {
                    if (!allParents.TryGetValue(anc, out var next)) break;
                    anc = next;
                }
            }
            foreach (var item in catalog.Items.Values)
            {
                if (!string.IsNullOrEmpty(item.ClassKey)) catalog.Weapons.Add(item.Tpl);
            }
            catalog.Weapons.Sort((a, b) => string.Compare(catalog.Items[a].Name, catalog.Items[b].Name, StringComparison.CurrentCulture));

            // 0.0.3-beta: precompute whether each item's compatibility subtree can reach a silencer.
            BuildLogic.BuildSilencerReachability(catalog);

            // Muzzle velocity base: default ammo InitialSpeed (m/s). Mods' Velocity are percent modifiers.
            foreach (var weaponTpl in catalog.Weapons)
            {
                var w = catalog.Items[weaponTpl];
                if (!string.IsNullOrEmpty(w.DefaultAmmo) && catalog.Items.TryGetValue(w.DefaultAmmo, out var ammo))
                    w.InitialSpeed = ammo.InitialSpeed;
            }

            BuildFactoryPresets(catalog, globals, jsonUtil, warn);
            BuildRecommendations(catalog);
            try { Gunsmith.BuildTasks(catalog, templates, ch, en, jsonUtil, warn); }
            catch (Exception ex) { warn("构建枪匠任务失败: " + ex.Message); }
            return catalog;
        }

        private static void BuildFactoryPresets(WorkbenchCatalog catalog, GlobalTable globals, JsonUtil jsonUtil, Action<string> warn)
        {
            var best = new Dictionary<string, (double score, Preset preset)>(StringComparer.OrdinalIgnoreCase);
            if (globals.ItemPresets != null)
            {
                foreach (var preset in globals.ItemPresets.Values)
                {
                    if (preset?.Items == null || preset.Items.Count == 0) continue;
                    var rootRow = preset.Items.FirstOrDefault(x => string.IsNullOrEmpty(x.ParentId)) ?? preset.Items[0];
                    var rootTpl = rootRow?.Template.ToString();
                    if (string.IsNullOrEmpty(rootTpl) || !catalog.Items.ContainsKey(rootTpl)) continue;
                    double score = 0;
                    if (preset.Encyclopedia != null && string.Equals(preset.Encyclopedia.ToString(), rootTpl, StringComparison.OrdinalIgnoreCase)) score += 100;
                    var pname = preset.Name ?? "";
                    if (pname.IndexOf("_std", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        pname.IndexOf("default", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        pname.IndexOf("standard", StringComparison.OrdinalIgnoreCase) >= 0) score += 20;
                    score -= preset.Items.Count / 100.0;
                    if (!best.TryGetValue(rootTpl, out var old) || score > old.score) best[rootTpl] = (score, preset);
                }
            }

            foreach (var weaponTpl in catalog.Weapons)
            {
                if (best.TryGetValue(weaponTpl, out var found))
                {
                    var tree = PresetToTree(catalog, found.preset);
                    if (tree != null)
                    {
                        catalog.Factory[weaponTpl] = tree;
                        var rootRow = found.preset.Items.FirstOrDefault(x => string.IsNullOrEmpty(x.ParentId)) ?? found.preset.Items[0];
                        if (rootRow?.Upd != null)
                        {
                            try
                            {
                                var updJson = jsonUtil.Serialize(rootRow.Upd);
                                using var doc = JsonDocument.Parse(updJson);
                                var u = doc.RootElement;
                                if (u.TryGetProperty("FireMode", out var fm) && fm.ValueKind == JsonValueKind.Object)
                                {
                                    var mode = GetString(fm, "FireMode");
                                    if (!string.IsNullOrEmpty(mode)) catalog.Items[weaponTpl].FactoryFireMode = mode;
                                }
                                if (u.TryGetProperty("Foldable", out var fold) && fold.ValueKind == JsonValueKind.Object)
                                {
                                    catalog.Items[weaponTpl].FactoryFoldable = true;
                                    catalog.FactoryFoldable.Add(weaponTpl);
                                }
                            }
                            catch (Exception ex) { warn("读取原厂根物品 upd 失败 " + weaponTpl + ": " + ex.Message); }
                        }
                    }
                }
                if (!catalog.Factory.ContainsKey(weaponTpl)) catalog.Factory[weaponTpl] = new BuildNode(weaponTpl);
                // 0.0.1-beta: baseline is the bare receiver; factory presets are kept as reference only.
                catalog.Baseline[weaponTpl] = new BuildNode(weaponTpl);
            }
        }

        private static BuildNode PresetToTree(WorkbenchCatalog catalog, Preset preset)
        {
            var rows = preset.Items;
            var rootRow = rows.FirstOrDefault(x => string.IsNullOrEmpty(x.ParentId)) ?? rows[0];
            var byId = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows) byId[row.Id.ToString()] = row;
            var children = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.ParentId)) continue;
                if (!children.TryGetValue(row.ParentId, out var list)) children[row.ParentId] = list = new List<Item>();
                list.Add(row);
            }

            BuildNode Visit(Item row, HashSet<string> seen)
            {
                var id = row.Id.ToString();
                var node = new BuildNode(row.Template.ToString());
                if (!seen.Add(id)) return node;
                if (children.TryGetValue(id, out var kids) && catalog.Items.TryGetValue(node.Tpl, out var parentItem))
                {
                    foreach (var kid in kids)
                    {
                        var slotName = kid.SlotId;
                        if (string.IsNullOrEmpty(slotName)) continue;
                        var slot = parentItem.FindSlot(slotName);
                        if (slot == null) continue;
                        var childTpl = kid.Template.ToString();
                        if (!slot.Allowed.Contains(childTpl, StringComparer.OrdinalIgnoreCase)) continue;
                        if (node.Mods.ContainsKey(slot.Name)) continue;
                        node.Mods[slot.Name] = Visit(kid, new HashSet<string>(seen, StringComparer.OrdinalIgnoreCase));
                    }
                }
                return node;
            }

            var tree = Visit(rootRow, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            return catalog.Items.ContainsKey(tree.Tpl) ? tree : null;
        }

        /// <summary>
        /// 0.0.1-beta: five factors (ergo, MOA, recoil, weight, muzzle velocity) on bare weapon data.
        /// RPM is added only for full-auto / burst weapons and never for pistol, shotgun or bolt-action sniper rifles.
        /// </summary>
        /// <summary>
        /// 0.0.3-alpha: rank by FACTORY PRESET stats (bare receivers are not a valid sample: 38 weapons have
        /// root COI = 0 and integrated/bullpup guns look artificially strong when bare). Weapons without a
        /// factory preset fall back to the bare receiver. MOA below 0.38 is excluded from normalization.
        /// </summary>
        private static void BuildRecommendations(WorkbenchCatalog catalog)
        {
            foreach (var group in catalog.Weapons.GroupBy(w => catalog.Items[w].ClassKey, StringComparer.OrdinalIgnoreCase))
            {
                var cls = group.Key;
                if (!ClassPolicies.IsAutoClass(cls)) continue;
                var policy = ClassPolicies.For(cls);
                var rows = new List<(string tpl, StatsDto stats, bool moaValid, bool rpm)>();
                foreach (var tpl in group)
                {
                    var tree = catalog.Factory.TryGetValue(tpl, out var f) ? f : new BuildNode(tpl);
                    var stats = BuildLogic.Stats(catalog, tree);
                    bool moaValid = stats.MoaValid && stats.Moa >= BuildLogic.MinBaselineMoa;
                    rows.Add((tpl, stats, moaValid, ClassPolicies.RpmApplies(cls, catalog.Items[tpl].FireModes)));
                }
                if (rows.Count == 0) continue;

                var bounds = new RecommendBounds
                {
                    MinErgo = rows.Min(x => x.stats.Ergo), MaxErgo = rows.Max(x => x.stats.Ergo),
                    MinRecoil = rows.Min(x => Rec(x.stats)), MaxRecoil = rows.Max(x => Rec(x.stats)),
                    MinWeight = rows.Min(x => x.stats.Weight), MaxWeight = rows.Max(x => x.stats.Weight),
                    MinVelocity = rows.Min(x => x.stats.Velocity), MaxVelocity = rows.Max(x => x.stats.Velocity),
                    MinRpm = rows.Min(x => x.stats.Rpm), MaxRpm = rows.Max(x => x.stats.Rpm)
                };
                var moaRows = rows.Where(x => x.moaValid).ToList();
                if (moaRows.Count > 0)
                {
                    bounds.HasMoa = true;
                    bounds.MinMoa = moaRows.Min(x => x.stats.Moa);
                    bounds.MaxMoa = moaRows.Max(x => x.stats.Moa);
                }
                catalog.RecommendBounds[cls] = bounds;

                var scores = new List<(string tpl, double score)>();
                foreach (var row in rows)
                    scores.Add((row.tpl, ScoreRow(row.stats, row.moaValid, row.rpm, policy, bounds)));

                int rank = 1;
                foreach (var row in scores.OrderByDescending(x => x.score).ThenBy(x => x.tpl, StringComparer.Ordinal))
                {
                    catalog.RecommendScore[row.tpl] = row.score;
                    catalog.RecommendRank[row.tpl] = rank++;
                }
            }
        }

        /// <summary>Score a user preset against the same factory-derived class bounds (base stats, no skills).</summary>
        public static double? ScoreForClass(WorkbenchCatalog catalog, string classKey, StatsDto stats, bool rpmApplies)
        {
            if (catalog == null || stats == null || !ClassPolicies.IsAutoClass(classKey)) return null;
            if (!catalog.RecommendBounds.TryGetValue(classKey ?? "", out var bounds)) return null;
            var policy = ClassPolicies.For(classKey);
            bool moaValid = stats.MoaValid && stats.Moa >= BuildLogic.MinBaselineMoa;
            return ScoreRow(stats, moaValid, rpmApplies, policy, bounds);
        }

        private static double ScoreRow(StatsDto stats, bool moaValid, bool rpmApplies, ClassPolicy policy, RecommendBounds b)
        {
            double wErgo = policy.RecErgo, wMoa = (moaValid && b.HasMoa) ? policy.RecMoa : 0, wRec = policy.RecRecoil;
            double wWeight = policy.RecWeight, wVel = policy.RecVelocity;
            double wRpm = rpmApplies ? policy.RecRpm : 0;
            double total = wErgo + wMoa + wRec + wWeight + wVel + wRpm;
            double s = 0.5;
            if (total > 0)
            {
                s = (wErgo * N(stats.Ergo, b.MinErgo, b.MaxErgo, false)
                     + wMoa * N(stats.Moa, b.MinMoa, b.MaxMoa, true)
                     + wRec * N(Rec(stats), b.MinRecoil, b.MaxRecoil, true)
                     + wWeight * N(stats.Weight, b.MinWeight, b.MaxWeight, true)
                     + wVel * N(stats.Velocity, b.MinVelocity, b.MaxVelocity, false)
                     + wRpm * N(stats.Rpm, b.MinRpm, b.MaxRpm, false)) / total;
            }
            return Math.Round(s * 100.0, 1);
        }

        private static double N(double v, double min, double max, bool lowerBetter)
        {
            if (Math.Abs(max - min) < 1e-9) return 0.5;
            double n = lowerBetter ? (max - v) / (max - min) : (v - min) / (max - min);
            return Math.Max(0, Math.Min(1, n));
        }

        private static double Rec(StatsDto s) => s.Vertical + s.Horizontal * 0.35;

        private static bool IsSilencerByParent(string id, Dictionary<string, string> allNames, Dictionary<string, string> allParents)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cur = id;
            while (!string.IsNullOrEmpty(cur) && seen.Add(cur))
            {
                if (cur == "550aa4cd4bdc2dd8348b456c") return true;
                if (allNames.TryGetValue(cur, out var name) && string.Equals(name, "Silencer", StringComparison.OrdinalIgnoreCase)) return true;
                if (!allParents.TryGetValue(cur, out var parent) || string.IsNullOrEmpty(parent)) break;
                cur = parent;
            }
            return false;
        }

        private static GlobalLocaleDictionary GetLocale(LocaleTable locales, string lang)
        {
            if (locales?.Global == null) return null;
            if (locales.Global.TryGetValue(lang, out var lazy)) return lazy?.Value;
            foreach (var kv in locales.Global)
            {
                if (lang == "ch" && (kv.Key.StartsWith("ch", StringComparison.OrdinalIgnoreCase) || kv.Key.StartsWith("zh", StringComparison.OrdinalIgnoreCase))) return kv.Value?.Value;
            }
            return null;
        }

        private static string Lookup(GlobalLocaleDictionary dict, string key)
        {
            if (dict != null && dict.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value)) return value;
            return null;
        }

        private static string GetString(JsonElement obj, string name)
        {
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.String) return v.GetString();
                if (v.ValueKind == JsonValueKind.Number) return v.GetRawText();
            }
            return null;
        }

        private static int GetInt(JsonElement obj, string name, int index, string field)
        {
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                int i = 0;
                foreach (var el in arr.EnumerateArray())
                {
                    if (i++ == index && el.ValueKind == JsonValueKind.Object && el.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
                }
            }
            return 0;
        }

        private static double GetDouble(JsonElement obj, string name)
        {
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
                if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ds)) return ds;
            }
            return 0;
        }

        private static List<string> GetStringArray(JsonElement obj, string name)
        {
            var list = new List<string>();
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
            {
                foreach (var x in v.EnumerateArray())
                {
                    if (x.ValueKind == JsonValueKind.String)
                    {
                        var s = x.GetString();
                        if (!string.IsNullOrEmpty(s)) list.Add(s);
                    }
                }
            }
            return list;
        }

        private static bool GetBool(JsonElement obj, string name)
        {
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.True) return true;
                if (v.ValueKind == JsonValueKind.False) return false;
                if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b)) return b;
            }
            return false;
        }
    }
}
