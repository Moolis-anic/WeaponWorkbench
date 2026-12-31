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
            var silencerChecks = new List<object>();
            foreach (var row in new[]
            {
                (label: "VSS 9x39", tpl: "57838ad32459774a17445cd2"),
                (label: "AS VAL", tpl: "57c44b372459772d2b39b8ce"),
                (label: "Kedr-B", tpl: "57f3c6bd24597738e730fa2f"),
                (label: "M4A1", tpl: "5447a9cd4bdc2dbd208b4567"),
                (label: "Glock 18C", tpl: "5b1fa9b25acfc40018633c01")
            })
            {
                if (!cat.Items.ContainsKey(row.tpl)) { silencerChecks.Add(new { row.label, row.tpl, found = false }); continue; }
                var req = BuildLogic.SilencerRequirementFor(cat, row.tpl);
                var bare = cat.Baseline.TryGetValue(row.tpl, out var bt) ? bt : new BuildNode(row.tpl);
                silencerChecks.Add(new
                {
                    row.label, row.tpl, found = true,
                    requirement = req.ToString(),
                    forced = req == SilencerRequirement.Forced,
                    unsolvable = req == SilencerRequirement.Unsolvable,
                    silencerAvailable = BuildLogic.CanReachSilencer(cat, row.tpl),
                    loudness = BuildLogic.Stats(cat, bare).Loudness
                });
            }

            // 0.0.3-beta: generation regression checks (suppressor on/off, optional parts, forced weapon).
            var generationChecks = new List<object>();
            int genPassed = 0, genFailed = 0;
            void GenCheck(string label, string tpl, OptionsDto opts, Func<BuildNode, bool> expect, string note)
            {
                if (!cat.Items.ContainsKey(tpl))
                {
                    generationChecks.Add(new { label, tpl, found = false, pass = false, note = "武器不存在" });
                    genFailed++;
                    return;
                }
                var policy = ClassPolicies.For(cat.Items[tpl].ClassKey);
                var bare = cat.Baseline.TryGetValue(tpl, out var bt) ? bt : new BuildNode(tpl);
                var weights = Optimizer.VariantWeights(policy, "balanced");
                ProposalDto p = null;
                try { p = new Optimizer(cat, tpl, opts, BuildLogic.Stats(cat, bare), weights).Run("balanced", "均衡", policy.BalancedName); }
                catch { p = null; }
                bool ok = p != null && (expect == null || expect(p.Tree));
                if (ok) genPassed++; else genFailed++;
                generationChecks.Add(new
                {
                    label, tpl, found = true,
                    proposals = p != null ? 1 : 0,
                    hasSilencer = p != null && BuildLogic.HasSilencer(cat, p.Tree),
                    ergo = p?.Stats?.Ergo, recoil = p != null ? new[] { p.Stats.Vertical, p.Stats.Horizontal } : (double[])null,
                    loudness = p?.Stats?.Loudness,
                    pass = ok, note
                });
            }
            GenCheck("M4A1 开启消音器", "5447a9cd4bdc2dbd208b4567", new OptionsDto { Suppressor = true },
                t => BuildLogic.HasSilencer(cat, t), "必须安装消音器");
            GenCheck("M4A1 关闭消音器", "5447a9cd4bdc2dbd208b4567", new OptionsDto { Suppressor = false },
                null, "不要求但允许消音器");
            var m4Opts = new OptionsDto();
            var m4Kinds = new List<OptionalKind>();
            foreach (var k in OptionalSlots.All)
            {
                if (!BuildLogic.OptionalAvailable(cat, "5447a9cd4bdc2dbd208b4567", k)) continue;
                m4Kinds.Add(k);
                switch (k)
                {
                    case OptionalKind.Magazine: m4Opts.Magazine = true; break;
                    case OptionalKind.Optic: m4Opts.Optic = true; break;
                    case OptionalKind.Tactical: m4Opts.Tactical = true; break;
                    case OptionalKind.Foregrip: m4Opts.Foregrip = true; break;
                    case OptionalKind.Bipod: m4Opts.Bipod = true; break;
                }
            }
            GenCheck("M4A1 全可选件", "5447a9cd4bdc2dbd208b4567", m4Opts,
                t => m4Kinds.All(k => BuildLogic.HasOptional(cat, t, k)), "已开启可选件必须安装：" + string.Join("/", m4Kinds));
            GenCheck("Mosin 开启消音器", "5bfd297f0db834001a669119", new OptionsDto { Suppressor = true },
                t => BuildLogic.HasSilencer(cat, t), "需要二级转接的消音器");
            GenCheck("VSS 关闭消音器", "57838ad32459774a17445cd2", new OptionsDto { Suppressor = false },
                t => BuildLogic.HasSilencer(cat, t), "结构强制消音");
            bool glockNoSil = !BuildLogic.CanReachSilencer(cat, "5b1fa9b25acfc40018633c01");
            if (glockNoSil) genPassed++; else genFailed++;
            generationChecks.Add(new
            {
                label = "Glock 18C 无兼容消音器", tpl = "5b1fa9b25acfc40018633c01", found = true,
                proposals = 0, hasSilencer = false, ergo = (double?)null, recoil = (double[])null, loudness = (double?)null,
                pass = glockNoSil, note = "开启消音器应返回明确错误"
            });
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

            // 0.0.4-alpha: every WeaponAssembly task must solve with all checks passing; impossible constraints
            // must return the closest build instead of failing.
            var gunsmithChecks = new List<object>();
            int gmPassed = 0, gmFailed = 0;
            foreach (var task in cat.GunsmithTasks)
            {
                GunsmithSolveResult r = null;
                try { r = WeaponWorkbench.Gunsmith.Solve(cat, task.WeaponTpl, task.Constraints); } catch { }
                bool pass = r != null && r.Found && r.Feasible && r.Checks.Count > 0 && r.Checks.All(c => c.Pass);
                if (pass) gmPassed++; else gmFailed++;
                gunsmithChecks.Add(new
                {
                    id = task.Id, quest = task.QuestName, variant = task.VariantLabel, weapon = task.WeaponName,
                    feasible = pass, violations = r?.Violations ?? 0, parts = r?.Parts?.Count ?? 0,
                    failedChecks = r?.Checks?.Where(c => !c.Pass).Select(c => c.Label).ToList() ?? new List<string>(),
                    pass
                });
            }
            GunsmithSolveResult neg = null;
            try { neg = WeaponWorkbench.Gunsmith.Solve(cat, "5447a9cd4bdc2dbd208b4567", new GunsmithConstraints { RecoilTotalMax = 10 }); } catch { }
            bool negPass = neg != null && neg.Found && !neg.Feasible && neg.Violations > 0 &&
                           ((neg.Checks != null && neg.Checks.Any(c => !c.Pass)) || neg.Conflicts > 0);
            if (negPass) gmPassed++; else gmFailed++;
            gunsmithChecks.Add(new
            {
                id = "negative-near-miss", quest = "不可行近失", variant = "", weapon = "M4A1",
                feasible = false, violations = neg?.Violations ?? 0, conflicts = neg?.Conflicts ?? 0, parts = neg?.Parts?.Count ?? 0,
                failedChecks = neg?.Checks?.Where(c => !c.Pass).Select(c => c.Label).ToList() ?? new List<string>(),
                pass = negPass
            });

            return new
            {
                profileId,
                tolerance = new { ergo = ErgoTolerance, recoil = RecoilTolerance },
                gunsmithPassed = gmPassed,
                gunsmithFailed = gmFailed,
                gunsmithChecks,
                passed,
                failed,
                rows,
                recoilProfOn = rowsOn,
                moaThreshold = BuildLogic.MinBaselineMoa,
                moaChecks,
                silencerChecks,
                generationPassed = genPassed,
                generationFailed = genFailed,
                generationChecks,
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
