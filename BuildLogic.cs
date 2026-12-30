using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace WeaponWorkbench
{
    public sealed class WorkbenchCatalog
    {
        public Dictionary<string, CatalogItem> Items { get; } = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        public List<string> Weapons { get; } = new List<string>();
        public Dictionary<string, BuildNode> Factory { get; } = new Dictionary<string, BuildNode>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, BuildNode> Baseline { get; } = new Dictionary<string, BuildNode>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, double> RecommendScore { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> RecommendRank { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, RecommendBounds> RecommendBounds { get; } = new Dictionary<string, RecommendBounds>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> FactoryFireModes { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> FactoryFoldable { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> KnownSilencerCategories { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class ValidationResult
    {
        public List<string> Errors { get; } = new List<string>();
        public List<string> MissingRequired { get; } = new List<string>();
        public List<string> OptionalViolations { get; } = new List<string>();
        public List<string> SuppressorViolations { get; } = new List<string>();
        public bool StructurallyValid => Errors.Count == 0 && MissingRequired.Count == 0;
    }

    public sealed class SlotRef
    {
        public List<string> Path { get; set; } = new List<string>();
        public BuildNode Parent { get; set; }
        public SlotDef Slot { get; set; }
        public BuildNode Current { get; set; }
    }

    public static class BuildLogic
    {
        /// <summary>
        /// EFT displays MOA as CenterOfImpact * 34.3775 * (1 - accuracy/100).
        /// When a barrel is installed its CenterOfImpact replaces the weapon's own value (it is not summed).
        /// These are base (no skill / mastery / armor) values.
        /// </summary>
        public const double MoaFactor = 34.3775;
        /// <summary>
        /// 0.0.3-alpha: a bare receiver MOA below 0.38 is treated as an invalid baseline (root COI is an artifact;
        /// the installed barrel COI replaces it). Such values never drive deltas or MOA optimization.
        /// </summary>
        public const double MinBaselineMoa = 0.38;

        public static StatsDto Stats(WorkbenchCatalog cat, BuildNode tree, ProfileSkills skills = null, bool applyProfRecoil = false)
        {
            var result = new StatsDto();
            if (tree == null || !cat.Items.TryGetValue(tree.Tpl ?? "", out var root)) return result;

            double weight = 0, ergoSum = 0, recoilMod = 0, recoilModFolded = 0, accuracy = 0, velocityMod = root.Velocity;
            double barrelCoi = 0;
            bool hasBarrelCoi = false;

            void Visit(BuildNode node, int depth, string slotName)
            {
                if (node == null || !cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                weight += Math.Max(0, item.Weight);
                ergoSum += item.Ergo;
                if (depth > 0)
                {
                    recoilMod += item.Recoil;
                    bool isStock = !string.IsNullOrEmpty(slotName) && slotName.StartsWith("mod_stock", StringComparison.OrdinalIgnoreCase);
                    if (!isStock) recoilModFolded += item.Recoil;
                    accuracy += item.Accuracy;
                    velocityMod += item.Velocity;
                    if (!string.IsNullOrEmpty(slotName) && slotName.StartsWith("mod_barrel", StringComparison.OrdinalIgnoreCase) && item.Coi > 0)
                    {
                        barrelCoi = item.Coi;
                        hasBarrelCoi = true;
                    }
                }
                foreach (var kv in node.Mods) Visit(kv.Value, depth + 1, kv.Key);
            }
            Visit(tree, 0, null);

            double coi = hasBarrelCoi ? barrelCoi : root.Coi;
            double baseErgo = root.Ergo;
            double profErgoBonus = skills != null ? baseErgo * (skills.ProfErgoPerLevel / 100.0) * skills.ProfLevel : 0.0;
            double profFactor = skills != null ? Math.Max(0.0, 1.0 - (skills.ProfRecoilPerLevel / 100.0) * skills.ProfLevel) : 1.0;

            double rawV = Math.Max(0, root.RecoilUp * (1.0 + recoilMod / 100.0));
            double rawH = Math.Max(0, root.RecoilBack * (1.0 + recoilMod / 100.0));
            double profV = Math.Max(0, rawV * profFactor);
            double profH = Math.Max(0, rawH * profFactor);
            double mainV = applyProfRecoil ? profV : rawV;
            double mainH = applyProfRecoil ? profH : rawH;
            double mainErgo = Math.Max(0, Math.Min(100, ergoSum + profErgoBonus));

            result.Weight = Math.Round(weight, 3);
            result.Ergo = Math.Round(mainErgo, 2);
            result.Vertical = Math.Round(mainV, 2);
            result.Horizontal = Math.Round(mainH, 2);
            result.Moa = Math.Round(Math.Max(0, coi * MoaFactor * (1.0 - accuracy / 100.0)), 2);
            result.MoaValid = coi > 0;
            result.Rpm = root.Rpm;
            result.Velocity = root.InitialSpeed > 0 ? Math.Round(Math.Max(0, root.InitialSpeed * (1.0 + velocityMod / 100.0)), 0) : 0;

            result.BaseErgo = Math.Round(baseErgo, 2);
            result.ProfErgoBonus = Math.Round(profErgoBonus, 2);
            result.ProfErgoPct = skills != null ? skills.ProfErgoPerLevel : 0;
            result.ProfRecoilPct = skills != null ? skills.ProfRecoilPerLevel : 0;
            result.ProfLevel = skills != null ? skills.ProfLevel : 0;
            result.ProfKey = skills != null ? (skills.ProfKey ?? "") : "";
            result.ProfLabel = skills != null ? (skills.ProfLabel ?? "") : "";
            result.RawVertical = Math.Round(rawV, 2);
            result.RawHorizontal = Math.Round(rawH, 2);
            result.ProfVertical = Math.Round(profV, 2);
            result.ProfHorizontal = Math.Round(profH, 2);
            result.ApplyProfRecoil = applyProfRecoil;

            // Folded stock reference: main stats stay unfolded (user decision); folded numbers are reference only.
            result.FoldedAvailable = tree.Folded && root.FactoryFoldable;
            if (result.FoldedAvailable)
            {
                double foldedV = Math.Max(0, root.RecoilUp * (1.0 + recoilModFolded / 100.0));
                double foldedH = Math.Max(0, root.RecoilBack * (1.0 + recoilModFolded / 100.0));
                if (applyProfRecoil) { foldedV *= profFactor; foldedH *= profFactor; }
                result.FoldedVertical = Math.Round(foldedV, 2);
                result.FoldedHorizontal = Math.Round(foldedH, 2);
            }

            // Vanilla weapon skill: combat-time estimate only, never part of the main (modding screen) values.
            if (skills != null)
            {
                result.WeaponSkillId = skills.WeaponSkillId ?? "";
                result.WeaponSkillLevel = skills.WeaponSkillLevel;
                result.CombatRecoilPct = skills.CombatRecoilPct;
                result.CombatErgoPct = skills.CombatErgoPct;
                double combatFactor = Math.Max(0.0, 1.0 - ProfileSkills.CombatRecoilPerLevel * skills.WeaponSkillLevel);
                result.CombatVertical = Math.Round(mainV * combatFactor, 2);
                result.CombatHorizontal = Math.Round(mainH * combatFactor, 2);
                result.CombatErgo = Math.Round(Math.Min(100, Math.Max(0, mainErgo + baseErgo * ProfileSkills.CombatErgoPerLevel * skills.WeaponSkillLevel)), 2);
            }
            else
            {
                result.CombatVertical = result.Vertical;
                result.CombatHorizontal = result.Horizontal;
                result.CombatErgo = result.Ergo;
            }
            return result;
        }

        public static void Walk(BuildNode node, Action<BuildNode, int> visit, int depth = 0)
        {
            if (node == null) return;
            visit(node, depth);
            foreach (var child in node.Mods.Values)
            {
                if (child != null) Walk(child, visit, depth + 1);
            }
        }

        public static int CountNodes(BuildNode node)
        {
            int count = 0;
            Walk(node, (_, _) => count++);
            return count;
        }

        public static bool HasSilencer(WorkbenchCatalog cat, BuildNode tree)
        {
            bool found = false;
            Walk(tree, (node, _) =>
            {
                if (cat.Items.TryGetValue(node.Tpl ?? "", out var item) && item.IsSilencer) found = true;
            });
            return found;
        }

        /// <summary>
        /// 0.0.3-alpha: true when a required slot only accepts silencers (VSS / AS VAL / Kedr-B integral muzzle).
        /// Such silencers are structural parts and stay allowed even when the optional suppressor switch is off.
        /// </summary>
        public static bool IsForcedSilencerSlot(WorkbenchCatalog cat, SlotDef slot)
        {
            if (cat == null || slot == null || !slot.Required) return false;
            bool any = false;
            foreach (var tpl in slot.Allowed)
            {
                if (string.IsNullOrEmpty(tpl) || slot.Excluded.Contains(tpl)) continue;
                if (!cat.Items.TryGetValue(tpl, out var item)) continue;
                if (item.ClassKey.Length > 0 || item.Suspicious) continue;
                any = true;
                if (!item.IsSilencer) return false;
            }
            return any;
        }

        /// <summary>True when no complete build of this weapon exists without a silencer (integral suppressed weapons).</summary>
        public static bool RequiresSilencer(WorkbenchCatalog cat, string weaponTpl)
        {
            if (cat == null || !cat.Items.TryGetValue(weaponTpl ?? "", out var root)) return false;
            return RequiresSilencerNode(cat, root, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        private static bool RequiresSilencerNode(WorkbenchCatalog cat, CatalogItem item, HashSet<string> seen)
        {
            if (item == null || !seen.Add(item.Tpl)) return false;
            foreach (var slot in item.Slots)
            {
                if (!slot.Required) continue;
                bool anyCandidate = false;
                bool anyNonSilencerCompletable = false;
                foreach (var tpl in slot.Allowed)
                {
                    if (string.IsNullOrEmpty(tpl) || slot.Excluded.Contains(tpl)) continue;
                    if (!cat.Items.TryGetValue(tpl, out var child)) continue;
                    if (child.ClassKey.Length > 0 || child.Suspicious) continue;
                    anyCandidate = true;
                    if (child.IsSilencer) continue;
                    if (!RequiresSilencerNode(cat, child, new HashSet<string>(seen, StringComparer.OrdinalIgnoreCase)))
                    {
                        anyNonSilencerCompletable = true;
                        break;
                    }
                }
                if (!anyCandidate || !anyNonSilencerCompletable) return true;
            }
            return false;
        }

        public static List<SlotRef> Slots(WorkbenchCatalog cat, BuildNode root)
        {
            var list = new List<SlotRef>();
            void Visit(BuildNode node, List<string> path)
            {
                if (!cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                foreach (var slot in item.Slots)
                {
                    node.Mods.TryGetValue(slot.Name, out var current);
                    list.Add(new SlotRef { Path = new List<string>(path), Parent = node, Slot = slot, Current = current });
                    if (current != null)
                    {
                        path.Add(slot.Name);
                        Visit(current, path);
                        path.RemoveAt(path.Count - 1);
                    }
                }
            }
            if (root != null) Visit(root, new List<string>());
            return list;
        }

        public static BuildNode SetAt(BuildNode root, List<string> parentPath, string slotName, BuildNode child)
        {
            var clone = root.Clone();
            var node = clone;
            foreach (var step in parentPath)
            {
                if (!node.Mods.TryGetValue(step, out node)) return null;
            }
            if (child == null) node.Mods.Remove(slotName);
            else node.Mods[slotName] = child;
            return clone;
        }

        public static bool TryGetNode(BuildNode root, List<string> parentPath, out BuildNode node)
        {
            node = root;
            foreach (var step in parentPath)
            {
                if (node == null || !node.Mods.TryGetValue(step, out node))
                {
                    node = null;
                    return false;
                }
            }
            return node != null;
        }

        public static string Key(BuildNode node)
        {
            if (node == null) return "";
            var sb = new StringBuilder();
            if (node.Folded) sb.Append("F|");
            AppendKey(node, sb);
            return sb.ToString();
        }

        private static void AppendKey(BuildNode node, StringBuilder sb)
        {
            sb.Append(node.Tpl).Append('(');
            foreach (var kv in node.Mods.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.Append(kv.Key).Append('=');
                AppendKey(kv.Value, sb);
                sb.Append(';');
            }
            sb.Append(')');
        }

        public static BuildNode StripOptional(WorkbenchCatalog cat, BuildNode node, OptionsDto options)
        {
            if (node == null) return null;
            var copy = new BuildNode(node.Tpl);
            if (!cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return copy;
            foreach (var kv in node.Mods)
            {
                var slot = item.FindSlot(kv.Key);
                if (slot == null) continue;
                var kind = OptionalSlots.Classify(slot.Name);
                if (kind != OptionalKind.None && !slot.Required && !options.IsEnabled(kind)) continue;
                if (!options.Suppressor && cat.Items.TryGetValue(kv.Value.Tpl ?? "", out var childItem) && childItem.IsSilencer && !IsForcedSilencerSlot(cat, slot)) continue;
                // If an adapter leads only to a silencer and suppressor is off, the adapter is harmless; keep it only when it exists.
                copy.Mods[kv.Key] = StripOptional(cat, kv.Value, options);
            }
            return copy;
        }

        public static ValidationResult Validate(WorkbenchCatalog cat, BuildNode tree, string weaponTpl, OptionsDto options, bool enforceOptionalPolicy)
        {
            var result = new ValidationResult();
            if (tree == null) { result.Errors.Add("预设树为空"); return result; }
            if (!cat.Items.TryGetValue(tree.Tpl ?? "", out var root)) { result.Errors.Add("根物品不存在：" + tree.Tpl); return result; }
            if (!string.Equals(tree.Tpl, weaponTpl, StringComparison.OrdinalIgnoreCase)) result.Errors.Add("根物品不是所选武器");

            var allNodes = new List<BuildNode>();

            void Visit(BuildNode node, bool isRoot, SlotDef parentSlot)
            {
                if (node == null) return;
                allNodes.Add(node);
                if (allNodes.Count > 255) { result.Errors.Add("配件数量超过 255 上限"); return; }
                if (!cat.Items.TryGetValue(node.Tpl ?? "", out var item)) { result.Errors.Add("物品不存在：" + node.Tpl); return; }
                if (!isRoot && item.ClassKey.Length > 0) { result.Errors.Add("配件槽位中出现了武器：" + item.Name); }
                bool forcedSilencer = parentSlot != null && IsForcedSilencerSlot(cat, parentSlot);
                if (enforceOptionalPolicy && !options.Suppressor && item.IsSilencer && !forcedSilencer) result.SuppressorViolations.Add("未开启消音器，却安装了：" + item.Name);

                foreach (var kv in node.Mods)
                {
                    var slot = item.FindSlot(kv.Key);
                    if (slot == null) { result.Errors.Add(item.Name + " 没有槽位 " + kv.Key); continue; }
                    var child = kv.Value;
                    if (child == null) continue;
                    if (!slot.Allowed.Contains(child.Tpl, StringComparer.OrdinalIgnoreCase)) result.Errors.Add(item.Name + " 的槽位 " + kv.Key + " 不接受 " + (cat.Items.TryGetValue(child.Tpl, out var ci) ? ci.Name : child.Tpl));
                    if (slot.Excluded.Contains(child.Tpl)) result.Errors.Add(item.Name + " 的槽位 " + kv.Key + " 排除了 " + (cat.Items.TryGetValue(child.Tpl, out var ce) ? ce.Name : child.Tpl));
                    var kind = OptionalSlots.Classify(slot.Name);
                    if (enforceOptionalPolicy && kind != OptionalKind.None && !slot.Required && !options.IsEnabled(kind))
                        result.OptionalViolations.Add("未开启可选件：" + item.Name + " / " + slot.Name);
                    Visit(child, false, slot);
                }
                foreach (var slot in item.Slots)
                {
                    if (slot.Required && !node.Mods.ContainsKey(slot.Name)) result.MissingRequired.Add(item.Name + " / " + slot.Name);
                }
            }

            Visit(tree, true, null);

            if (enforceOptionalPolicy && options != null)
            {
                foreach (var kind in OptionalSlots.All)
                {
                    if (!options.IsEnabled(kind)) continue;
                    if (!HasOptional(tree, kind)) result.OptionalViolations.Add("已开启可选件但未安装：" + kind);
                }
            }

            // Conflicts are pairwise and can be declared by either side.
            for (int i = 0; i < allNodes.Count; i++)
            {
                if (!cat.Items.TryGetValue(allNodes[i].Tpl ?? "", out var a)) continue;
                for (int j = i + 1; j < allNodes.Count; j++)
                {
                    if (!cat.Items.TryGetValue(allNodes[j].Tpl ?? "", out var b)) continue;
                    if (a.Conflicts.Contains(b.Tpl) || b.Conflicts.Contains(a.Tpl))
                        result.Errors.Add("配件冲突：" + a.Name + " × " + b.Name);
                }
            }
            return result;
        }

        public static bool HasOptional(BuildNode tree, OptionalKind kind)
        {
            bool found = false;
            void Visit(BuildNode node)
            {
                if (node == null) return;
                foreach (var kv in node.Mods)
                {
                    if (OptionalSlots.Classify(kv.Key) == kind) found = true;
                    Visit(kv.Value);
                }
            }
            Visit(tree);
            return found;
        }

        public static List<object> Parts(WorkbenchCatalog cat, BuildNode tree)
        {
            var list = new List<object>();
            if (tree == null) return list;
            Walk(tree, (node, depth) =>
            {
                if (depth == 0) return;
                if (!cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                list.Add(new
                {
                    tpl = item.Tpl, name = item.Name, shortName = item.ShortName,
                    weight = item.Weight, ergo = item.Ergo, recoil = item.Recoil,
                    accuracy = item.Accuracy, coi = item.Coi, velocity = item.Velocity,
                    silencer = item.IsSilencer
                });
            });
            return list;
        }

        public static string SanitizeWeaponName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Weapon";
            var sb = new StringBuilder();
            bool lastSpace = false;
            foreach (char c in raw)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-';
                if (ok) { sb.Append(c); lastSpace = false; }
                else if (char.IsWhiteSpace(c) || c == '.' || c == '_' || c == '/' || c == '\\')
                {
                    if (!lastSpace) { sb.Append(' '); lastSpace = true; }
                }
            }
            var s = sb.ToString().Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Length == 0 ? "Weapon" : s;
        }
    }
}
