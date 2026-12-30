using System;
using System.Collections.Generic;

namespace WeaponWorkbench
{
    public static class ClassPolicies
    {
        public static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["assaultRifle"] = "突击步枪",
            ["assaultCarbine"] = "突击卡宾枪",
            ["smg"] = "冲锋枪",
            ["pistol"] = "手枪",
            ["shotgun"] = "霰弹枪",
            ["sniperRifle"] = "栓动狙击步枪",
            ["marksmanRifle"] = "精确射手步枪",
            ["machinegun"] = "机枪",
            ["grenadeLauncher"] = "榴弹发射器",
            ["specialWeapon"] = "特殊武器"
        };

        private static readonly Dictionary<string, ClassPolicy> Policies = new Dictionary<string, ClassPolicy>(StringComparer.OrdinalIgnoreCase)
        {
            ["assaultRifle"] = new ClassPolicy
            {
                Key = "assaultRifle", Label = "突击步枪", Recoil = 45, Ergo = 25, Moa = 10, Weight = 20,
                RecErgo = 20, RecMoa = 15, RecRecoil = 35, RecWeight = 15, RecVelocity = 10, RecRpm = 5,
                PrimaryName = "Low Recoil", BalancedName = "Balanced", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速、射速"
            },
            ["assaultCarbine"] = new ClassPolicy
            {
                Key = "assaultCarbine", Label = "突击卡宾枪", Recoil = 45, Ergo = 25, Moa = 10, Weight = 20,
                RecErgo = 20, RecMoa = 15, RecRecoil = 35, RecWeight = 15, RecVelocity = 10, RecRpm = 5,
                PrimaryName = "Low Recoil", BalancedName = "Balanced", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速、射速"
            },
            ["smg"] = new ClassPolicy
            {
                Key = "smg", Label = "冲锋枪", Recoil = 40, Ergo = 30, Moa = 5, Weight = 25,
                RecErgo = 25, RecMoa = 5, RecRecoil = 30, RecWeight = 20, RecVelocity = 5, RecRpm = 15,
                PrimaryName = "Control", BalancedName = "Balanced", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速、射速"
            },
            ["machinegun"] = new ClassPolicy
            {
                Key = "machinegun", Label = "机枪", Recoil = 50, Ergo = 10, Moa = 5, Weight = 35,
                RecErgo = 10, RecMoa = 10, RecRecoil = 35, RecWeight = 20, RecVelocity = 10, RecRpm = 15,
                PrimaryName = "Control", BalancedName = "Sustained", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速、射速"
            },
            ["pistol"] = new ClassPolicy
            {
                Key = "pistol", Label = "手枪", Recoil = 45, Ergo = 35, Moa = 5, Weight = 15,
                RecErgo = 30, RecMoa = 10, RecRecoil = 35, RecWeight = 15, RecVelocity = 10, RecRpm = 0,
                PrimaryName = "Control", BalancedName = "Balanced", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速"
            },
            ["sniperRifle"] = new ClassPolicy
            {
                Key = "sniperRifle", Label = "栓动狙击步枪", Recoil = 15, Ergo = 15, Moa = 50, Weight = 20,
                RecErgo = 15, RecMoa = 40, RecRecoil = 15, RecWeight = 15, RecVelocity = 15, RecRpm = 0,
                PrimaryName = "Precision", BalancedName = "Balanced", AgileName = "Lightweight",
                RecommendNote = "人机、MOA、后坐、重量、初速"
            },
            ["marksmanRifle"] = new ClassPolicy
            {
                Key = "marksmanRifle", Label = "精确射手步枪", Recoil = 30, Ergo = 20, Moa = 35, Weight = 15,
                RecErgo = 15, RecMoa = 30, RecRecoil = 25, RecWeight = 10, RecVelocity = 20, RecRpm = 0,
                PrimaryName = "Precision", BalancedName = "Balanced", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速"
            },
            ["shotgun"] = new ClassPolicy
            {
                Key = "shotgun", Label = "霰弹枪", Recoil = 40, Ergo = 35, Moa = 5, Weight = 20,
                RecErgo = 25, RecMoa = 5, RecRecoil = 40, RecWeight = 15, RecVelocity = 15, RecRpm = 0,
                PrimaryName = "Control", BalancedName = "Balanced", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速"
            },
            ["grenadeLauncher"] = new ClassPolicy
            {
                Key = "grenadeLauncher", Label = "榴弹发射器", AutoGenerate = false,
                BalancedName = "Manual", PrimaryName = "Manual", AgileName = "Manual"
            },
            ["specialWeapon"] = new ClassPolicy
            {
                Key = "specialWeapon", Label = "特殊武器", AutoGenerate = false,
                BalancedName = "Manual", PrimaryName = "Manual", AgileName = "Manual"
            }
        };

        public static ClassPolicy For(string classKey)
        {
            if (!string.IsNullOrEmpty(classKey) && Policies.TryGetValue(classKey, out var p)) return p;
            return new ClassPolicy
            {
                Key = string.IsNullOrEmpty(classKey) ? "unknown" : classKey,
                Label = string.IsNullOrEmpty(classKey) ? "未知类别" : classKey,
                Recoil = 40, Ergo = 25, Moa = 15, Weight = 20,
                RecErgo = 20, RecMoa = 15, RecRecoil = 35, RecWeight = 15, RecVelocity = 10, RecRpm = 5,
                BalancedName = "Balanced", PrimaryName = "Primary", AgileName = "Agile",
                RecommendNote = "人机、MOA、后坐、重量、初速、射速"
            };
        }

        public static IEnumerable<ClassPolicy> All()
        {
            return Policies.Values;
        }

        public static bool IsAutoClass(string classKey)
        {
            return Policies.TryGetValue(classKey ?? "", out var p) && p.AutoGenerate;
        }

        /// <summary>RPM only counts for full-auto / burst weapons, and never for pistol, shotgun or bolt-action sniper rifles.</summary>
        public static bool RpmApplies(string classKey, IEnumerable<string> fireModes)
        {
            if (string.IsNullOrEmpty(classKey)) return false;
            if (classKey.Equals("pistol", StringComparison.OrdinalIgnoreCase) ||
                classKey.Equals("shotgun", StringComparison.OrdinalIgnoreCase) ||
                classKey.Equals("sniperRifle", StringComparison.OrdinalIgnoreCase)) return false;
            if (fireModes == null) return false;
            foreach (var m in fireModes)
            {
                if (string.Equals(m, "fullauto", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m, "burst", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
