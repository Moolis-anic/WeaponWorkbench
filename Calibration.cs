using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;

namespace WeaponWorkbench
{
    /// <summary>
    /// 0.0.2-preview self-test: recompute the nine GunSmith presets and the PL-15 Balanced preset from the
    /// live catalog + profile skills and compare against the user's in-game readings.
    /// </summary>
    public static class Calibration
    {
        public const double ErgoTolerance = 0.5;
        public const double RecoilTolerance = 2.0;

        private sealed class Expect
        {
            public int Index;
            public double Ergo;
            public double Vertical;
            public double Horizontal;
            public bool FoldedRef;
            public string Note = "";
        }

        private static readonly Expect[] Gunsmith =
        {
            new Expect { Index = 1, Ergo = 61.66, Vertical = 332, Horizontal = 437 },
            new Expect { Index = 2, Ergo = 77.00, Vertical = 96, Horizontal = 242, FoldedRef = true, Note = "折叠参考值" },
            new Expect { Index = 3, Ergo = 74.00, Vertical = 24, Horizontal = 118 },
            new Expect { Index = 4, Ergo = 91.00, Vertical = 52, Horizontal = 121 },
            new Expect { Index = 5, Ergo = 91.20, Vertical = 135, Horizontal = 160 },
            new Expect { Index = 6, Ergo = 90.50, Vertical = 59, Horizontal = 145 },
            new Expect { Index = 7, Ergo = 100.00, Vertical = 43, Horizontal = 122 },
            new Expect { Index = 8, Ergo = 93.25, Vertical = 31, Horizontal = 83 },
            new Expect { Index = 9, Ergo = 92.48, Vertical = 329, Horizontal = 236 }
        };

        public static object Run(WorkbenchCatalog cat, SaveServer saveServer, string profileId)
        {
            var rows = new List<object>();
            var rowsOn = new List<object>();
            var ctx = SkillService.Context(saveServer, profileId);
            List<WeaponBuild> builds = null;
            try
            {
                if (!string.IsNullOrEmpty(profileId) && MongoId.IsValidMongoId(profileId))
                    builds = saveServer.GetProfile(new MongoId(profileId))?.UserBuildData?.WeaponBuilds;
            }
            catch { }

            int passed = 0, failed = 0;
            foreach (var exp in Gunsmith)
            {
                var rx = new Regex("^GunSmith\\s+" + exp.Index + "\\b", RegexOptions.IgnoreCase);
                var build = builds?.FirstOrDefault(b => rx.IsMatch(b.Name ?? ""));
                if (build == null)
                {
                    rows.Add(new { preset = "GunSmith " + exp.Index, found = false, pass = false, note = "存档中未找到该预设" });
                    failed++;
                    continue;
                }
                var tree = WorkbenchService.BuildFromItems(build.Items, build.Root);
                if (tree == null || !cat.Items.TryGetValue(tree.Tpl ?? "", out var root))
                {
                    rows.Add(new { preset = "GunSmith " + exp.Index, name = build.Name, found = true, pass = false, note = "无法解析预设" });
                    failed++;
                    continue;
                }
                var skills = ctx.For(tree.Tpl, root.ClassKey);
                var s = BuildLogic.Stats(cat, tree, skills, false);
                var sOn = BuildLogic.Stats(cat, tree, skills, true);

                double ergoCalc = s.Ergo;
                double vCalc = exp.FoldedRef && s.FoldedAvailable ? s.FoldedVertical : s.Vertical;
                double hCalc = exp.FoldedRef && s.FoldedAvailable ? s.FoldedHorizontal : s.Horizontal;
                double ergoDiff = Math.Round(ergoCalc - exp.Ergo, 2);
                double vDiff = Math.Round(vCalc - exp.Vertical, 1);
                double hDiff = Math.Round(hCalc - exp.Horizontal, 1);
                bool pass = Math.Abs(ergoDiff) <= ErgoTolerance && Math.Abs(vDiff) <= RecoilTolerance && Math.Abs(hDiff) <= RecoilTolerance;
                if (pass) passed++; else failed++;

                rows.Add(new
                {
                    preset = "GunSmith " + exp.Index,
                    name = build.Name,
                    weapon = root.Name,
                    found = true,
                    foldedRef = exp.FoldedRef && s.FoldedAvailable,
                    ergoCalc = s.Ergo, ergoGame = exp.Ergo, ergoDiff, ergoPass = Math.Abs(ergoDiff) <= ErgoTolerance,
                    recoilCalc = new[] { vCalc, hCalc }, recoilGame = new[] { exp.Vertical, exp.Horizontal },
                    recoilDiff = new[] { vDiff, hDiff }, recoilPass = Math.Abs(vDiff) <= RecoilTolerance && Math.Abs(hDiff) <= RecoilTolerance,
                    prof = s.ProfLabel + " Lv." + s.ProfLevel, profErgoBonus = s.ProfErgoBonus,
                    foldedAvailable = s.FoldedAvailable, folded = s.FoldedAvailable ? new[] { s.FoldedVertical, s.FoldedHorizontal } : null,
                    pass, note = exp.Note
                });
                rowsOn.Add(new
                {
                    preset = "GunSmith " + exp.Index,
                    recoilCalc = new[] { exp.FoldedRef && sOn.FoldedAvailable ? sOn.FoldedVertical : sOn.Vertical, exp.FoldedRef && sOn.FoldedAvailable ? sOn.FoldedHorizontal : sOn.Horizontal },
                    recoilGame = new[] { exp.Vertical, exp.Horizontal }
                });
            }

            // PL-15 Balanced (user-created preset) expected 258/210 from BA-modified values.
            var pl = builds?.FirstOrDefault(b => string.Equals(b.Name ?? "", "PL-15 - Balanced", StringComparison.OrdinalIgnoreCase));
            if (pl != null)
            {
                var tree = WorkbenchService.BuildFromItems(pl.Items, pl.Root);
                if (tree != null && cat.Items.TryGetValue(tree.Tpl ?? "", out var root))
                {
                    var skills = ctx.For(tree.Tpl, root.ClassKey);
                    var s = BuildLogic.Stats(cat, tree, skills, false);
                    var sOn = BuildLogic.Stats(cat, tree, skills, true);
                    double vDiff = Math.Round(s.Vertical - 258, 1), hDiff = Math.Round(s.Horizontal - 210, 1);
                    bool pass = Math.Abs(vDiff) <= RecoilTolerance && Math.Abs(hDiff) <= RecoilTolerance;
                    if (pass) passed++; else failed++;
                    rows.Add(new
                    {
                        preset = "PL-15 Balanced", name = pl.Name, weapon = root.Name, found = true, foldedRef = false,
                        ergoCalc = s.Ergo, ergoGame = (double?)null, ergoDiff = (double?)null, ergoPass = true,
                        recoilCalc = new[] { s.Vertical, s.Horizontal }, recoilGame = new[] { 258.0, 210.0 },
                        recoilDiff = new[] { vDiff, hDiff }, recoilPass = pass,
                        prof = s.ProfLabel + " Lv." + s.ProfLevel, profErgoBonus = s.ProfErgoBonus,
                        foldedAvailable = s.FoldedAvailable, folded = (double[])(s.FoldedAvailable ? new[] { s.FoldedVertical, s.FoldedHorizontal } : null),
                        pass, note = "默认关闭熟练度后坐修正；开启后 " + sOn.Vertical.ToString("0.#") + "/" + sOn.Horizontal.ToString("0.#")
                    });
                }
            }

            // 0.0.3-alpha diagnostics: MOA validity (bare < 0.38 invalid), factory ranking basis, forced silencer slots.
            object MoaCheck(string label, string tpl)
            {
                if (!cat.Items.ContainsKey(tpl)) return new { label, tpl, found = false, pass = false };
                var bareTree = cat.Baseline.TryGetValue(tpl, out var bt) ? bt : new BuildNode(tpl);
                var factoryTree = cat.Factory.TryGetValue(tpl, out var ft) ? ft : new BuildNode(tpl);
                var bare = BuildLogic.Stats(cat, bareTree);
                var fac = BuildLogic.Stats(cat, factoryTree);
                bool bareValid = bare.MoaValid && bare.Moa >= BuildLogic.MinBaselineMoa;
                bool facValid = fac.MoaValid && fac.Moa >= BuildLogic.MinBaselineMoa;
                return new
                {
                    label, tpl, found = true,
                    bareMoa = bare.Moa, bareMoaValid = bare.MoaValid, bareBaselineValid = bareValid,
                    factoryMoa = fac.Moa, factoryMoaValid = fac.MoaValid, factoryComparable = facValid,
                    pass = true
                };
            }
            var moaChecks = new List<object>
            {
                MoaCheck("Glock 18C", "5b1fa9b25acfc40018633c01"),
                MoaCheck("PL-15", "602a9740da11d6478d5a06dc"),
                MoaCheck("M4A1", "5447a9cd4bdc2dbd208b4567"),
                MoaCheck("VSS 9x39", "57838ad32459774a17445cd2")
            };
            var silencerChecks = new[]
            {
                new { label = "VSS 9x39", tpl = "57838ad32459774a17445cd2", forced = BuildLogic.RequiresSilencer(cat, "57838ad32459774a17445cd2") },
                new { label = "AS VAL", tpl = "57c44b372459772d2b39b8ce", forced = BuildLogic.RequiresSilencer(cat, "57c44b372459772d2b39b8ce") },
                new { label = "Kedr-B", tpl = "57f3c6bd24597738e730fa2f", forced = BuildLogic.RequiresSilencer(cat, "57f3c6bd24597738e730fa2f") },
                new { label = "M4A1", tpl = "5447a9cd4bdc2dbd208b4567", forced = BuildLogic.RequiresSilencer(cat, "5447a9cd4bdc2dbd208b4567") }
            };
            var recommendTop = new List<object>();
            foreach (var cls in new[] { "assaultRifle", "marksmanRifle", "machinegun", "pistol" })
            {
                var top = cat.RecommendRank.Where(x => cat.Items.TryGetValue(x.Key, out var wi) && string.Equals(wi.ClassKey, cls, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => x.Value).Take(3)
                    .Select(x =>
                    {
                        var st = BuildLogic.Stats(cat, cat.Factory.TryGetValue(x.Key, out var ft) ? ft : new BuildNode(x.Key));
                        return new { tpl = x.Key, name = cat.Items[x.Key].Name, rank = x.Value, score = cat.RecommendScore.TryGetValue(x.Key, out var sc) ? sc : 0, moa = st.Moa, moaValid = st.MoaValid };
                    }).ToList();
                recommendTop.Add(new { cls, top });
            }

            return new
            {
                profileId,
                tolerance = new { ergo = ErgoTolerance, recoil = RecoilTolerance },
                passed,
                failed,
                rows,
                recoilProfOn = rowsOn,
                moaThreshold = BuildLogic.MinBaselineMoa,
                moaChecks,
                silencerChecks,
                recommendBasis = "factory",
                recommendTop,
                skillsConfig = new
                {
                    loaded = SkillsExtendedConfig.Loaded,
                    path = SkillsExtendedConfig.SourcePath,
                    rules = SkillsExtendedConfig.Describe()
                }
            };
        }
    }
}
