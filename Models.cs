using System;
using System.Collections.Generic;
using System.Linq;

namespace WeaponWorkbench
{
    public enum OptionalKind
    {
        None,
        Magazine,
        Optic,
        Tactical,
        Foregrip,
        Bipod
    }

    public sealed class SlotDef
    {
        public string Name { get; set; } = "";
        public bool Required { get; set; }
        public List<string> Allowed { get; set; } = new List<string>();
        public HashSet<string> Excluded { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class CatalogItem
    {
        public string Tpl { get; set; } = "";
        public string Name { get; set; } = "";
        public string ShortName { get; set; } = "";
        public string EnShortName { get; set; } = "";
        public string ClassKey { get; set; } = "";
        public string Caliber { get; set; } = "";
        public double Weight { get; set; }
        public double Ergo { get; set; }
        public double Recoil { get; set; }
        public double Accuracy { get; set; }
        public double Coi { get; set; }
        public double RecoilUp { get; set; }
        public double RecoilBack { get; set; }
        public double Rpm { get; set; }
        public double Velocity { get; set; }
        public double InitialSpeed { get; set; }
        public double Loudness { get; set; }
        public string DefaultAmmo { get; set; } = "";
        public List<string> FireModes { get; set; } = new List<string>();
        public bool IsSilencer { get; set; }
        public bool Suspicious { get; set; }
        public List<SlotDef> Slots { get; set; } = new List<SlotDef>();
        public HashSet<string> Conflicts { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string FactoryFireMode { get; set; } = "single";
        public bool FactoryFoldable { get; set; }

        // 0.0.4-alpha: parent-chain tpls (for WeaponAssembly hasItemFromCategory) and inventory data.
        public HashSet<string> Ancestors { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public int MagCapacity { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double ExtraSizeLeft { get; set; }
        public double ExtraSizeRight { get; set; }
        public double ExtraSizeUp { get; set; }
        public double ExtraSizeDown { get; set; }
        public bool ExtraSizeForceAdd { get; set; }
        public string FoldedSlot { get; set; } = "";
        public bool Foldable { get; set; }
        public double SizeReduceRight { get; set; }

        public SlotDef FindSlot(string name)
        {
            for (int i = 0; i < Slots.Count; i++)
            {
                if (string.Equals(Slots[i].Name, name, StringComparison.OrdinalIgnoreCase)) return Slots[i];
            }
            return null;
        }
    }

    public sealed class BuildNode
    {
        public string Tpl { get; set; } = "";
        public bool Folded { get; set; }
        public Dictionary<string, BuildNode> Mods { get; set; } = new Dictionary<string, BuildNode>(StringComparer.OrdinalIgnoreCase);

        public BuildNode() { }
        public BuildNode(string tpl) { Tpl = tpl; }

        public BuildNode Clone()
        {
            var copy = new BuildNode(Tpl) { Folded = Folded };
            foreach (var kv in Mods) copy.Mods[kv.Key] = kv.Value.Clone();
            return copy;
        }
    }

    public sealed class StatsDto
    {
        public double Weight { get; set; }
        public double Ergo { get; set; }
        public double Vertical { get; set; }
        public double Horizontal { get; set; }
        public double Moa { get; set; }
        // 0.0.3-alpha: false when no valid COI (bare receiver without a barrel and root COI = 0).
        public bool MoaValid { get; set; }
        public double Rpm { get; set; }
        public double Velocity { get; set; }
        // 0.0.3-beta: sum of mods' Loudness ("开火声音"); negative = quieter. Informational only.
        public double Loudness { get; set; }
        // 0.0.4-alpha: task-check stats (plain values, no skills). RecoilTotal = Vertical + Horizontal.
        public double RecoilTotal { get; set; }
        public int MagCapacity { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Folded { get; set; }

        // 0.0.2-preview: skill breakdown. Main stats use unfolded calculation (user decision);
        // folded values are exposed as reference only.
        public double BaseErgo { get; set; }
        public double ProfErgoBonus { get; set; }
        public double ProfErgoPct { get; set; }
        public double ProfRecoilPct { get; set; }
        public int ProfLevel { get; set; }
        public string ProfKey { get; set; } = "";
        public string ProfLabel { get; set; } = "";
        public double RawVertical { get; set; }
        public double RawHorizontal { get; set; }
        public double ProfVertical { get; set; }
        public double ProfHorizontal { get; set; }
        public bool ApplyProfRecoil { get; set; }
        public bool FoldedAvailable { get; set; }
        public double FoldedVertical { get; set; }
        public double FoldedHorizontal { get; set; }
        public string WeaponSkillId { get; set; } = "";
        public int WeaponSkillLevel { get; set; }
        public double CombatRecoilPct { get; set; }
        public double CombatErgoPct { get; set; }
        public double CombatVertical { get; set; }
        public double CombatHorizontal { get; set; }
        public double CombatErgo { get; set; }
    }

    public sealed class OptionsDto
    {
        public bool Suppressor { get; set; }
        public double? MaxWeight { get; set; }
        public bool Magazine { get; set; }
        public bool Optic { get; set; }
        public bool Tactical { get; set; }
        public bool Foregrip { get; set; }
        public bool Bipod { get; set; }

        public bool IsEnabled(OptionalKind kind)
        {
            return kind switch
            {
                OptionalKind.Magazine => Magazine,
                OptionalKind.Optic => Optic,
                OptionalKind.Tactical => Tactical,
                OptionalKind.Foregrip => Foregrip,
                OptionalKind.Bipod => Bipod,
                _ => true
            };
        }
    }

    public sealed class EvaluateRequest
    {
        public string WeaponTpl { get; set; } = "";
        public BuildNode Tree { get; set; }
        public OptionsDto Options { get; set; } = new OptionsDto();
        public string ProfileId { get; set; } = "";
        public bool ApplyProfRecoil { get; set; }
    }

    public sealed class GenerateRequest
    {
        public string WeaponTpl { get; set; } = "";
        public OptionsDto Options { get; set; } = new OptionsDto();
        public string ProfileId { get; set; } = "";
        public bool ApplyProfRecoil { get; set; }
    }

    public sealed class SaveBuildRequest
    {
        public string ProfileId { get; set; } = "";
        public string WeaponTpl { get; set; } = "";
        public BuildNode Tree { get; set; }
        public string Name { get; set; } = "";
        public string Mode { get; set; } = "create";
        public string TargetId { get; set; } = "";
    }

    public sealed class RenameBuildRequest
    {
        public string ProfileId { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public sealed class ClassPolicy
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public double Recoil { get; set; }
        public double Ergo { get; set; }
        public double Moa { get; set; }
        public double Weight { get; set; }
        public double RecErgo { get; set; }
        public double RecMoa { get; set; }
        public double RecRecoil { get; set; }
        public double RecWeight { get; set; }
        public double RecVelocity { get; set; }
        public double RecRpm { get; set; }
        public string PrimaryName { get; set; } = "Primary";
        public string BalancedName { get; set; } = "Balanced";
        public string AgileName { get; set; } = "Agile";
        public string RecommendNote { get; set; } = "";
        public bool AutoGenerate { get; set; } = true;

        public Dictionary<string, double> BalancedWeights()
        {
            return new Dictionary<string, double>
            {
                ["recoil"] = Recoil,
                ["ergo"] = Ergo,
                ["moa"] = Moa,
                ["weight"] = Weight
            };
        }
    }

    /// <summary>Per-class normalization bounds computed from factory preset stats (0.0.3-alpha).</summary>
    public sealed class RecommendBounds
    {
        public double MinErgo { get; set; }
        public double MaxErgo { get; set; }
        public double MinRecoil { get; set; }
        public double MaxRecoil { get; set; }
        public double MinMoa { get; set; }
        public double MaxMoa { get; set; }
        public double MinWeight { get; set; }
        public double MaxWeight { get; set; }
        public double MinVelocity { get; set; }
        public double MaxVelocity { get; set; }
        public double MinRpm { get; set; }
        public double MaxRpm { get; set; }
        public bool HasMoa { get; set; }
    }

    public sealed class WeaponCardDto
    {
        public string Kind { get; set; } = "weapon";
        public string Tpl { get; set; } = "";
        public string Name { get; set; } = "";
        public string ShortName { get; set; } = "";
        public string ClassKey { get; set; } = "";
        public string ClassLabel { get; set; } = "";
        public string Caliber { get; set; } = "";
        public double Rpm { get; set; }
        public List<string> FireModes { get; set; } = new List<string>();
        public bool RpmApplies { get; set; }
        public StatsDto Stats { get; set; }
        public string ProfKey { get; set; } = "";
        public string ProfLabel { get; set; } = "";
        public int ProfLevel { get; set; }
        public double? RecommendScore { get; set; }
        public int? RecommendRank { get; set; }
        public bool Auto { get; set; }
        public bool HasFactory { get; set; }
        public bool ForcedSilencer { get; set; }
    }

    public sealed class PresetCardDto
    {
        public string Kind { get; set; } = "preset";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string WeaponTpl { get; set; } = "";
        public string WeaponName { get; set; } = "";
        public string ShortName { get; set; } = "";
        public string ClassKey { get; set; } = "";
        public string ClassLabel { get; set; } = "";
        public string Caliber { get; set; } = "";
        public double Rpm { get; set; }
        public bool RpmApplies { get; set; }
        public StatsDto Stats { get; set; }
        public double? RecommendScore { get; set; }
        public int? RecommendRank { get; set; }
        public string Source { get; set; } = "";
        public string SourceLabel { get; set; } = "";
        public int ItemCount { get; set; }
    }

    public static class OptionalSlots
    {
        public static OptionalKind Classify(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return OptionalKind.None;
            if (slotName.StartsWith("mod_magazine", StringComparison.OrdinalIgnoreCase)) return OptionalKind.Magazine;
            if (slotName.StartsWith("mod_scope", StringComparison.OrdinalIgnoreCase) ||
                slotName.StartsWith("mod_mount", StringComparison.OrdinalIgnoreCase)) return OptionalKind.Optic;
            if (slotName.StartsWith("mod_tactical", StringComparison.OrdinalIgnoreCase) ||
                slotName.StartsWith("mod_flashlight", StringComparison.OrdinalIgnoreCase)) return OptionalKind.Tactical;
            if (slotName.StartsWith("mod_foregrip", StringComparison.OrdinalIgnoreCase)) return OptionalKind.Foregrip;
            if (slotName.StartsWith("mod_bipod", StringComparison.OrdinalIgnoreCase)) return OptionalKind.Bipod;
            return OptionalKind.None;
        }

        public static readonly OptionalKind[] All =
        {
            OptionalKind.Magazine, OptionalKind.Optic, OptionalKind.Tactical,
            OptionalKind.Foregrip, OptionalKind.Bipod
        };
    }
}
