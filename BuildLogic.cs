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
        // 0.0.3-beta: item tpl -> whether its slot subtree can reach a silencer (includes the item itself).
        public Dictionary<string, bool> ReachesSilencer { get; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // 0.0.3-beta: item tpl -> bitmask of OptionalKind slots reachable in its subtree (non-required slots with candidates).
        public Dictionary<string, int> OptionalReachMask { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // 0.0.3-beta: per optional kind, whether an item can reach a direct slot of that kind without
        // traversing other optional slot kinds (e.g. no mod_tactical detour for a bipod).
        // 0.0.4-alpha: WeaponAssembly tasks parsed from TemplateTable.Quests.
        public List<GunsmithTask> GunsmithTasks { get; } = new List<GunsmithTask>();
        public Dictionary<string, bool>[] StrictOptionalReach { get; } =
            Enumerable.Range(0, 6).Select(_ => new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)).ToArray();
    }

    public sealed class ValidationResult
    {
        public List<string> Errors { get; } = new List<string>();
        public List<string> MissingRequired { get; } = new List<string>();
        public List<string> OptionalViolations { get; } = new List<string>();
        // 0.0.4-alpha: conflict errors are kept in Errors (UI) and mirrored here so task solving can treat
        // them as soft violations while searching instead of rejecting the whole state.
        public List<string> ConflictErrors { get; } = new List<string>();
        public bool StructurallyValid => Errors.Count == 0 && MissingRequired.Count == 0;
    }

    /// <summary>0.0.3-beta: distinguishes "must use a silencer" from "no complete build exists at all".</summary>
    public enum SilencerRequirement
    {
        None,
        Forced,
        Unsolvable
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

            double weight = 0, ergoSum = 0, recoilMod = 0, recoilModFolded = 0, accuracy = 0, velocityMod = root.Velocity, loudness = 0;
            double barrelCoi = 0;
            bool hasBarrelCoi = false;

            void Visit(BuildNode node, int depth, string slotName)
            {
                if (node == null || !cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                weight += Math.Max(0, item.Weight);
                ergoSum += item.Ergo;
                loudness += item.Loudness;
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
            result.Loudness = Math.Round(loudness, 0);
            result.RecoilTotal = Math.Round(result.Vertical + result.Horizontal, 2);
            result.Folded = tree.Folded && root.FactoryFoldable;
            result.MagCapacity = MagCapacityOf(cat, tree);
            var fp = Footprint(cat, tree);
            result.Width = fp.Width;
            result.Height = fp.Height;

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
        /// 0.0.3-beta: valid attachment candidates of a slot (excludes weapons, suspicious mods and excluded tpls).
        /// </summary>
        public static List<CatalogItem> SlotCandidates(WorkbenchCatalog cat, SlotDef slot)
        {
            var list = new List<CatalogItem>();
            if (cat == null || slot == null) return list;
            foreach (var tpl in slot.Allowed)
            {
                if (string.IsNullOrEmpty(tpl) || slot.Excluded.Contains(tpl)) continue;
                if (!cat.Items.TryGetValue(tpl, out var item)) continue;
                if (item.ClassKey.Length > 0 || item.Suspicious) continue;
                list.Add(item);
            }
            return list;
        }

        /// <summary>True when a required slot only accepts silencers (VSS / AS VAL / Kedr-B integral muzzle).</summary>
        public static bool IsForcedSilencerSlot(WorkbenchCatalog cat, SlotDef slot)
        {
            if (cat == null || slot == null || !slot.Required) return false;
            var candidates = SlotCandidates(cat, slot);
            return candidates.Count > 0 && candidates.All(c => c.IsSilencer);
        }

        /// <summary>
        /// 0.0.3-beta tri-state: None = can complete without a silencer; Forced = every complete build needs one;
        /// Unsolvable = a required slot has no completable candidate (must NOT be presented as "forced silencer").
        /// </summary>
        public static SilencerRequirement SilencerRequirementFor(WorkbenchCatalog cat, string weaponTpl)
        {
            if (cat == null || !cat.Items.TryGetValue(weaponTpl ?? "", out var root)) return SilencerRequirement.None;
            return SilencerNeedNode(cat, root, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        private static SilencerRequirement SilencerNeedNode(WorkbenchCatalog cat, CatalogItem item, HashSet<string> seen)
        {
            if (item == null || !seen.Add(item.Tpl)) return SilencerRequirement.None;
            bool needsSilencer = false;
            foreach (var slot in item.Slots)
            {
                if (!slot.Required) continue;
                var candidates = SlotCandidates(cat, slot);
                if (candidates.Count == 0) return SilencerRequirement.Unsolvable;
                bool anyNone = false, anyForced = false, anyUsable = false;
                foreach (var child in candidates)
                {
                    if (child.IsSilencer) { anyUsable = true; anyForced = true; continue; }
                    var need = SilencerNeedNode(cat, child, new HashSet<string>(seen, StringComparer.OrdinalIgnoreCase));
                    if (need == SilencerRequirement.Unsolvable) continue;
                    anyUsable = true;
                    if (need == SilencerRequirement.None) { anyNone = true; break; }
                    anyForced = true;
                }
                if (!anyUsable) return SilencerRequirement.Unsolvable;
                if (!anyNone)
                {
                    if (anyForced) needsSilencer = true;
                    else return SilencerRequirement.Unsolvable;
                }
            }
            return needsSilencer ? SilencerRequirement.Forced : SilencerRequirement.None;
        }

        /// <summary>0.0.3-beta: precompute item -> whether its slot subtree can reach a silencer (any depth).</summary>
        public static void BuildSilencerReachability(WorkbenchCatalog cat)
        {
            if (cat == null) return;
            cat.ReachesSilencer.Clear();
            cat.OptionalReachMask.Clear();
            for (int k = 0; k < cat.StrictOptionalReach.Length; k++) cat.StrictOptionalReach[k].Clear();
            foreach (var tpl in cat.Items.Keys)
            {
                ComputeReachSilencer(cat, tpl, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                ComputeOptionalMask(cat, tpl, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            }
            for (int k = 1; k <= 5; k++)
            {
                var kind = (OptionalKind)k;
                foreach (var tpl in cat.Items.Keys)
                    ComputeStrictOptionalReach(cat, tpl, kind, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            }
        }

        private static bool ComputeStrictOptionalReach(WorkbenchCatalog cat, string tpl, OptionalKind target, HashSet<string> visiting)
        {
            if (string.IsNullOrEmpty(tpl) || !cat.Items.TryGetValue(tpl, out var item)) return false;
            var cache = cat.StrictOptionalReach[(int)target];
            if (cache.TryGetValue(tpl, out var cached)) return cached;
            if (!visiting.Add(tpl)) return false;
            bool found = false;
            foreach (var slot in item.Slots)
            {
                var kind = OptionalSlots.Classify(slot.Name);
                if (!slot.Required && kind == target && SlotCandidates(cat, slot).Count > 0) { found = true; break; }
                if (kind != OptionalKind.None && kind != target) continue;
                foreach (var child in SlotCandidates(cat, slot))
                {
                    if (ComputeStrictOptionalReach(cat, child.Tpl, target, visiting)) { found = true; break; }
                }
                if (found) break;
            }
            visiting.Remove(tpl);
            cache[tpl] = found;
            return found;
        }

        public static bool CanReachStrictOptional(WorkbenchCatalog cat, string tpl, OptionalKind kind)
        {
            if (cat == null || string.IsNullOrEmpty(tpl) || kind == OptionalKind.None) return false;
            var cache = cat.StrictOptionalReach[(int)kind];
            if (cache.TryGetValue(tpl, out var cached)) return cached;
            return ComputeStrictOptionalReach(cat, tpl, kind, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        public static bool CanSlotProvideStrictOptional(WorkbenchCatalog cat, SlotDef slot, OptionalKind kind)
        {
            if (cat == null || slot == null || kind == OptionalKind.None) return false;
            foreach (var child in SlotCandidates(cat, slot))
            {
                if (CanReachStrictOptional(cat, child.Tpl, kind)) return true;
            }
            return false;
        }

        private static int ComputeOptionalMask(WorkbenchCatalog cat, string tpl, HashSet<string> visiting)
        {
            if (string.IsNullOrEmpty(tpl) || !cat.Items.TryGetValue(tpl, out var item)) return 0;
            if (cat.OptionalReachMask.TryGetValue(tpl, out var cached)) return cached;
            if (!visiting.Add(tpl)) return 0;
            int mask = 0;
            foreach (var slot in item.Slots)
            {
                var kind = OptionalSlots.Classify(slot.Name);
                if (!slot.Required && kind != OptionalKind.None && SlotCandidates(cat, slot).Count > 0)
                    mask |= 1 << (int)kind;
                foreach (var child in SlotCandidates(cat, slot))
                    mask |= ComputeOptionalMask(cat, child.Tpl, visiting);
            }
            visiting.Remove(tpl);
            cat.OptionalReachMask[tpl] = mask;
            return mask;
        }

        public static bool CanReachOptional(WorkbenchCatalog cat, string tpl, OptionalKind kind)
        {
            if (cat == null || string.IsNullOrEmpty(tpl) || kind == OptionalKind.None) return false;
            int bit = 1 << (int)kind;
            if (cat.OptionalReachMask.TryGetValue(tpl, out var mask)) return (mask & bit) != 0;
            mask = ComputeOptionalMask(cat, tpl, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            return (mask & bit) != 0;
        }

        public static bool CanSlotReachOptional(WorkbenchCatalog cat, SlotDef slot, OptionalKind kind)
        {
            if (cat == null || slot == null || kind == OptionalKind.None) return false;
            if (!slot.Required && OptionalSlots.Classify(slot.Name) == kind && SlotCandidates(cat, slot).Count > 0) return true;
            foreach (var child in SlotCandidates(cat, slot))
            {
                if (CanReachOptional(cat, child.Tpl, kind)) return true;
            }
            return false;
        }

        private static bool ComputeReachSilencer(WorkbenchCatalog cat, string tpl, HashSet<string> visiting)
        {
            if (string.IsNullOrEmpty(tpl) || !cat.Items.TryGetValue(tpl, out var item)) return false;
            if (cat.ReachesSilencer.TryGetValue(tpl, out var cached)) return cached;
            if (item.IsSilencer) { cat.ReachesSilencer[tpl] = true; return true; }
            if (!visiting.Add(tpl)) return false;
            bool found = false;
            foreach (var slot in item.Slots)
            {
                foreach (var child in SlotCandidates(cat, slot))
                {
                    if (child.IsSilencer || ComputeReachSilencer(cat, child.Tpl, visiting)) { found = true; break; }
                }
                if (found) break;
            }
            visiting.Remove(tpl);
            cat.ReachesSilencer[tpl] = found;
            return found;
        }

        public static bool CanReachSilencer(WorkbenchCatalog cat, string tpl)
        {
            if (cat == null || string.IsNullOrEmpty(tpl)) return false;
            if (cat.ReachesSilencer.TryGetValue(tpl, out var cached)) return cached;
            return ComputeReachSilencer(cat, tpl, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        public static bool CanSlotReachSilencer(WorkbenchCatalog cat, SlotDef slot)
        {
            if (cat == null || slot == null) return false;
            foreach (var child in SlotCandidates(cat, slot))
            {
                if (CanReachSilencer(cat, child.Tpl)) return true;
            }
            return false;
        }

        /// <summary>0.0.3-beta: true when the weapon has a reachable non-required slot for this optional kind.</summary>
        public static bool OptionalAvailable(WorkbenchCatalog cat, string weaponTpl, OptionalKind kind)
        {
            if (cat == null || string.IsNullOrEmpty(weaponTpl) || !cat.Items.ContainsKey(weaponTpl)) return false;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>();
            seen.Add(weaponTpl); queue.Enqueue(weaponTpl);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (!cat.Items.TryGetValue(cur, out var item)) continue;
                foreach (var slot in item.Slots)
                {
                    if (!slot.Required && OptionalSlots.Classify(slot.Name) == kind && SlotCandidates(cat, slot).Count > 0) return true;
                    foreach (var allowed in slot.Allowed)
                    {
                        if (!cat.Items.ContainsKey(allowed) || !seen.Add(allowed)) continue;
                        queue.Enqueue(allowed);
                    }
                }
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
                // 0.0.3-beta: silencers are allowed even when the suppressor switch is off (not required, but permitted).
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
                    {
                        // 0.0.3-beta: allow an adapter/mount sitting in a disabled optional slot (e.g. a bipod
                        // adapter on a tactical rail) when it is needed to satisfy an enabled optional goal.
                        bool neededForGoal = false;
                        foreach (var enabledKind in OptionalSlots.All)
                        {
                            if (!options.IsEnabled(enabledKind)) continue;
                            if (CanReachOptional(cat, child.Tpl, enabledKind)) { neededForGoal = true; break; }
                        }
                        if (!neededForGoal) result.OptionalViolations.Add("未开启可选件：" + item.Name + " / " + slot.Name);
                    }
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
                    if (!HasOptional(cat, tree, kind)) result.OptionalViolations.Add("已开启可选件但未安装：" + kind);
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
                    {
                        var msg = "配件冲突：" + a.Name + " × " + b.Name;
                        result.Errors.Add(msg);
                        result.ConflictErrors.Add(msg);
                    }
                }
            }
            return result;
        }

        public static bool HasOptional(BuildNode tree, OptionalKind kind)
        {
            return HasOptional(null, tree, kind);
        }

        public static bool HasOptional(WorkbenchCatalog cat, BuildNode tree, OptionalKind kind)
        {
            bool found = false;
            void Visit(BuildNode node)
            {
                if (node == null) return;
                foreach (var kv in node.Mods)
                {
                    if (OptionalSlots.Classify(kv.Key) == kind && kv.Value != null)
                    {
                        // 0.0.3-beta: a bipod adapter/mount alone is not a bipod; require the terminal item.
                        bool terminal = kind != OptionalKind.Bipod || cat == null || !CanReachStrictOptional(cat, kv.Value.Tpl, kind);
                        if (terminal) found = true;
                    }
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
                    loudness = item.Loudness, silencer = item.IsSilencer
                });
            });
            return list;
        }

        /// <summary>
        /// 0.0.4-alpha: inventory footprint. Root width/height plus the largest extension on each side
        /// (mods extend a side by their ExtraSize*, they do not stack). Folded weapons ignore the FoldedSlot subtree.
        /// </summary>
        public static (double Width, double Height) Footprint(WorkbenchCatalog cat, BuildNode tree)
        {
            if (cat == null || tree == null || !cat.Items.TryGetValue(tree.Tpl ?? "", out var root)) return (0, 0);
            double w = root.Width > 0 ? root.Width : 1, h = root.Height > 0 ? root.Height : 1;
            double left = 0, right = 0, up = 0, down = 0;
            var folded = tree.Folded && root.FactoryFoldable;
            void Visit(BuildNode node, string slotName, int depth)
            {
                if (node == null || !cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                if (depth > 0)
                {
                    if (folded && !string.IsNullOrEmpty(root.FoldedSlot) && string.Equals(slotName, root.FoldedSlot, StringComparison.OrdinalIgnoreCase)) return;
                    left = Math.Max(left, item.ExtraSizeLeft);
                    right = Math.Max(right, item.ExtraSizeRight);
                    up = Math.Max(up, item.ExtraSizeUp);
                    down = Math.Max(down, item.ExtraSizeDown);
                }
                foreach (var kv in node.Mods) Visit(kv.Value, kv.Key, depth + 1);
            }
            Visit(tree, null, 0);
            return (w + left + right, h + up + down);
        }

        /// <summary>Capacity of the installed mod_magazine item (0 when none).</summary>
        public static int MagCapacityOf(WorkbenchCatalog cat, BuildNode tree)
        {
            int cap = 0;
            void Visit(BuildNode node, string slotName)
            {
                if (node == null) return;
                if (!string.IsNullOrEmpty(slotName) && slotName.StartsWith("mod_magazine", StringComparison.OrdinalIgnoreCase) &&
                    cat.Items.TryGetValue(node.Tpl ?? "", out var mag))
                    cap = Math.Max(cap, mag.MagCapacity);
                foreach (var kv in node.Mods) Visit(kv.Value, kv.Key);
            }
            Visit(tree, null);
            return cap;
        }

        /// <summary>True when an installed attachment (depth &gt; 0) equals tpl.</summary>
        public static bool HasItem(BuildNode tree, string tpl)
        {
            bool found = false;
            void Visit(BuildNode node, int depth)
            {
                if (node == null || found) return;
                if (depth > 0 && string.Equals(node.Tpl, tpl, StringComparison.OrdinalIgnoreCase)) { found = true; return; }
                foreach (var kv in node.Mods) Visit(kv.Value, depth + 1);
            }
            Visit(tree, 0);
            return found;
        }

        /// <summary>True when an installed attachment belongs to the category (parent chain contains catTpl).</summary>
        public static bool HasCategory(WorkbenchCatalog cat, BuildNode tree, string catTpl)
        {
            bool found = false;
            void Visit(BuildNode node, int depth)
            {
                if (node == null || found) return;
                if (depth > 0 && cat.Items.TryGetValue(node.Tpl ?? "", out var item) &&
                    (string.Equals(item.Tpl, catTpl, StringComparison.OrdinalIgnoreCase) || item.Ancestors.Contains(catTpl)))
                {
                    found = true; return;
                }
                foreach (var kv in node.Mods) Visit(kv.Value, depth + 1);
            }
            Visit(tree, 0);
            return found;
        }

        public static bool IsCategoryItem(WorkbenchCatalog cat, string tpl, string catTpl)
        {
            return cat != null && cat.Items.TryGetValue(tpl ?? "", out var item) &&
                   (string.Equals(item.Tpl, catTpl, StringComparison.OrdinalIgnoreCase) || item.Ancestors.Contains(catTpl));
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
