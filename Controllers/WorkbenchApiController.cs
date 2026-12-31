using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace WeaponWorkbench.Controllers
{
    [ApiController]
    [Route("weapon-workbench/api")]
    public sealed class WorkbenchApiController : ControllerBase
    {
        private readonly BuildController _buildController;
        private readonly SaveServer _saveServer;
        private readonly ProfileActivityService _activity;
        private readonly JsonUtil _jsonUtil;

        public WorkbenchApiController(BuildController buildController, SaveServer saveServer, ProfileActivityService activity, JsonUtil jsonUtil)
        {
            _buildController = buildController;
            _saveServer = saveServer;
            _activity = activity;
            _jsonUtil = jsonUtil;
        }

        private IActionResult Guard(bool mutation)
        {
            var remote = HttpContext?.Connection?.RemoteIpAddress;
            bool local = remote != null && IPAddress.IsLoopback(remote);
            bool authenticated = HttpContext?.User?.Identity?.IsAuthenticated == true;
            if (!local && !authenticated) return StatusCode(403, new { error = "仅允许本机访问，或先通过 SPT 网页登录" });
            if (mutation && !string.Equals(Request.Headers["X-Workbench-Request"].ToString(), "1", StringComparison.Ordinal))
                return StatusCode(403, new { error = "缺少请求标记，已拒绝写入" });
            return null;
        }

        private IActionResult EnsureCatalog()
        {
            if (WorkbenchStore.EnsureCatalog() && WorkbenchStore.Catalog != null) return null;
            return StatusCode(503, new { error = "WeaponWorkbench 目录尚未加载：" + (WorkbenchStore.CatalogError ?? "请查看服务器日志") });
        }

        private static object SkillSummary(ProfileSkills s, bool applyProfRecoil)
        {
            return new
            {
                profileLoaded = s.ProfileLoaded,
                configLoaded = s.ConfigLoaded,
                profKey = s.ProfKey, profLabel = s.ProfLabel, profSkillId = s.ProfSkillId, profLevel = s.ProfLevel,
                profErgoPct = s.ProfErgoPerLevel, profRecoilPct = s.ProfRecoilPerLevel,
                weaponSkillId = s.WeaponSkillId, weaponSkillLevel = s.WeaponSkillLevel,
                combatRecoilPct = s.CombatRecoilPct, combatErgoPct = s.CombatErgoPct,
                applyProfRecoil
            };
        }

        [HttpGet("bootstrap")]
        public IActionResult Bootstrap()
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var cat = WorkbenchStore.Catalog;
            var profiles = WorkbenchService.Profiles(_saveServer, _jsonUtil, _activity);
            var classes = ClassPolicies.All().Select(p => new
            {
                key = p.Key, label = p.Label, recoil = p.Recoil, ergo = p.Ergo, moa = p.Moa, weight = p.Weight,
                recErgo = p.RecErgo, recMoa = p.RecMoa, recRecoil = p.RecRecoil, recWeight = p.RecWeight,
                recVelocity = p.RecVelocity, recRpm = p.RecRpm,
                primaryName = p.PrimaryName, balancedName = p.BalancedName, agileName = p.AgileName,
                recommendNote = p.RecommendNote, auto = p.AutoGenerate
            }).ToList();
            return Ok(new
            {
                version = "0.0.4-alpha",
                maxNameLength = WorkbenchStore.MaxNameLength,
                profiles,
                classes,
                stats = new { weapons = cat.Weapons.Count, items = cat.Items.Count, factoryPresets = cat.Factory.Count(x => cat.Items.ContainsKey(x.Key) && x.Value.Mods.Count > 0), gunsmithTasks = cat.GunsmithTasks.Count },
                catalog = WorkbenchStore.CatalogVersion()
            });
        }

        [HttpGet("weapons")]
        public IActionResult Weapons([FromQuery] string profileId = "")
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var cat = WorkbenchStore.Catalog;
            var ctx = SkillService.Context(_saveServer, profileId);
            var weapons = new List<WeaponCardDto>();
            foreach (var tpl in cat.Weapons)
            {
                var item = cat.Items[tpl];
                var policy = ClassPolicies.For(item.ClassKey);
                var baseline = cat.Baseline.TryGetValue(tpl, out var b) ? b : new BuildNode(tpl);
                var skills = ctx.For(tpl, item.ClassKey);
                var stats = BuildLogic.Stats(cat, baseline, skills, false);
                weapons.Add(new WeaponCardDto
                {
                    Tpl = item.Tpl, Name = item.Name, ShortName = item.ShortName, ClassKey = item.ClassKey,
                    ClassLabel = policy.Label, Caliber = item.Caliber.Replace("Caliber", ""), Rpm = item.Rpm,
                    FireModes = item.FireModes, RpmApplies = ClassPolicies.RpmApplies(item.ClassKey, item.FireModes),
                    Stats = stats, ProfKey = skills.ProfKey, ProfLabel = skills.ProfLabel, ProfLevel = skills.ProfLevel,
                    RecommendScore = cat.RecommendScore.TryGetValue(tpl, out var s) ? s : (double?)null,
                    RecommendRank = cat.RecommendRank.TryGetValue(tpl, out var r) ? r : (int?)null,
                    Auto = policy.AutoGenerate,
                    HasFactory = cat.Factory.TryGetValue(tpl, out var f) && f.Mods.Count > 0,
                    ForcedSilencer = BuildLogic.SilencerRequirementFor(cat, tpl) == SilencerRequirement.Forced
                });
            }

            // 0.0.3-alpha: user presets join the same recommendation pool, scored on base stats against factory bounds.
            var presets = new List<PresetCardDto>();
            if (!string.IsNullOrWhiteSpace(profileId))
            {
                foreach (var build in WorkbenchService.Builds(profileId, _saveServer))
                {
                    if (build.Tree == null || !cat.Items.TryGetValue(build.WeaponTpl ?? "", out var wi)) continue;
                    var policy = ClassPolicies.For(wi.ClassKey);
                    var pstats = BuildLogic.Stats(cat, build.Tree);
                    bool rpm = ClassPolicies.RpmApplies(wi.ClassKey, wi.FireModes);
                    presets.Add(new PresetCardDto
                    {
                        Id = build.Id, Name = build.Name, WeaponTpl = wi.Tpl, WeaponName = wi.Name,
                        ShortName = wi.ShortName, ClassKey = wi.ClassKey, ClassLabel = policy.Label,
                        Caliber = wi.Caliber.Replace("Caliber", ""), Rpm = wi.Rpm, RpmApplies = rpm,
                        Stats = pstats,
                        RecommendScore = CatalogBuilder.ScoreForClass(cat, wi.ClassKey, pstats, rpm),
                        Source = build.Source, SourceLabel = build.SourceLabel, ItemCount = build.ItemCount
                    });
                }
            }

            // Merge weapon and preset ranks within each class (same pool, different card colour in the UI).
            var rankGroups = new Dictionary<string, List<(double score, string sortKey, WeaponCardDto w, PresetCardDto p)>>(StringComparer.OrdinalIgnoreCase);
            void AddRank(string cls, double score, string sortKey, WeaponCardDto w, PresetCardDto p)
            {
                if (!rankGroups.TryGetValue(cls ?? "", out var list)) rankGroups[cls ?? ""] = list = new List<(double, string, WeaponCardDto, PresetCardDto)>();
                list.Add((score, sortKey, w, p));
            }
            foreach (var w in weapons)
                if (w.RecommendScore.HasValue) AddRank(w.ClassKey, w.RecommendScore.Value, w.Tpl + "|" + w.Name, w, null);
            foreach (var p in presets)
                if (p.RecommendScore.HasValue) AddRank(p.ClassKey, p.RecommendScore.Value, p.WeaponTpl + "|" + p.Name, null, p);
            foreach (var kv in rankGroups)
            {
                int rank = 1;
                foreach (var e in kv.Value.OrderByDescending(x => x.score).ThenBy(x => x.sortKey, StringComparer.Ordinal))
                {
                    if (e.w != null) e.w.RecommendRank = rank; else e.p.RecommendRank = rank;
                    rank++;
                }
            }

            return Ok(new { weapons, presets, profileId });
        }

        [HttpGet("weapon/{tpl}")]
        public IActionResult Weapon(string tpl, [FromQuery] string profileId = "")
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var cat = WorkbenchStore.Catalog;
            if (!cat.Items.TryGetValue(tpl ?? "", out var weapon)) return NotFound(new { error = "武器不存在" });
            var policy = ClassPolicies.For(weapon.ClassKey);
            var baseline = cat.Baseline.TryGetValue(tpl, out var b) ? b : new BuildNode(tpl);
            var factory = cat.Factory.TryGetValue(tpl, out var f) ? f : new BuildNode(tpl);
            var ctx = SkillService.Context(_saveServer, profileId);
            var skills = ctx.For(tpl, weapon.ClassKey);

            // Only ship the reachable compatibility closure for this weapon.
            var reachable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>();
            reachable.Add(tpl); queue.Enqueue(tpl);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (!cat.Items.TryGetValue(cur, out var ci)) continue;
                foreach (var slot in ci.Slots)
                {
                    foreach (var allowed in slot.Allowed)
                    {
                        if (!cat.Items.ContainsKey(allowed) || !reachable.Add(allowed)) continue;
                        queue.Enqueue(allowed);
                    }
                }
            }
            var items = new List<object>();
            foreach (var id in reachable)
            {
                var it = cat.Items[id];
                items.Add(new
                {
                    tpl = it.Tpl, name = it.Name, shortName = it.ShortName, enShortName = it.EnShortName,
                    weight = it.Weight, ergo = it.Ergo, recoil = it.Recoil, accuracy = it.Accuracy,
                    coi = it.Coi, velocity = it.Velocity, loudness = it.Loudness, silencer = it.IsSilencer, classKey = it.ClassKey,
                    slots = it.Slots.Select(s => new { name = s.Name, required = s.Required, allowed = s.Allowed, excluded = s.Excluded.ToArray() }).ToList()
                });
            }
            var silencerReq = BuildLogic.SilencerRequirementFor(cat, tpl);
            return Ok(new
            {
                weapon = new { tpl = weapon.Tpl, name = weapon.Name, shortName = weapon.ShortName, enShortName = weapon.EnShortName, classKey = weapon.ClassKey, classLabel = policy.Label, caliber = weapon.Caliber.Replace("Caliber", ""), rpm = weapon.Rpm, fireModes = weapon.FireModes, rpmApplies = ClassPolicies.RpmApplies(weapon.ClassKey, weapon.FireModes), defaultAmmo = weapon.DefaultAmmo, factoryFoldable = weapon.FactoryFoldable },
                policy,
                factory,
                baseline,
                baselineStats = BuildLogic.Stats(cat, baseline, skills, false),
                factoryStats = BuildLogic.Stats(cat, factory, skills, false),
                forcedSilencer = silencerReq == SilencerRequirement.Forced,
                unsolvable = silencerReq == SilencerRequirement.Unsolvable,
                silencerAvailable = BuildLogic.CanReachSilencer(cat, tpl),
                skills = SkillSummary(skills, false),
                items
            });
        }

        [HttpPost("evaluate")]
        public IActionResult Evaluate([FromBody] EvaluateRequest req)
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            if (req == null || req.Tree == null) return BadRequest(new { error = "缺少预设树" });
            var cat = WorkbenchStore.Catalog;
            if (!cat.Items.ContainsKey(req.WeaponTpl ?? "")) return BadRequest(new { error = "武器不存在" });
            var options = req.Options ?? new OptionsDto();
            var root = cat.Items[req.WeaponTpl];
            var ctx = SkillService.Context(_saveServer, req.ProfileId);
            var skills = ctx.For(req.WeaponTpl, root.ClassKey);
            var stats = BuildLogic.Stats(cat, req.Tree, skills, req.ApplyProfRecoil);
            var v = BuildLogic.Validate(cat, req.Tree, req.WeaponTpl, options, false);
            bool silencer = BuildLogic.HasSilencer(cat, req.Tree);
            var optional = new Dictionary<string, bool>();
            foreach (var kind in OptionalSlots.All) optional[kind.ToString().ToLowerInvariant()] = BuildLogic.HasOptional(cat, req.Tree, kind);
            string code = "";
            try { code = WeaponCodec.Encode(cat, req.Tree); } catch { }
            return Ok(new
            {
                valid = v.StructurallyValid,
                errors = v.Errors,
                missingRequired = v.MissingRequired,
                stats,
                parts = BuildLogic.Parts(cat, req.Tree),
                hasSilencer = silencer,
                overweight = options.MaxWeight.HasValue && stats.Weight > options.MaxWeight.Value + 1e-9,
                code,
                optional,
                skills = SkillSummary(skills, req.ApplyProfRecoil)
            });
        }

        [HttpPost("generate")]
        public async Task<IActionResult> Generate([FromBody] GenerateRequest req, CancellationToken ct)
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            if (req == null || !WorkbenchStore.Catalog.Items.ContainsKey(req.WeaponTpl ?? "")) return BadRequest(new { error = "武器不存在" });
            var result = await Task.Run(() => GenerateCore(req), ct);
            if (!result.Ok) return BadRequest(new { error = result.Error });
            return Ok(result.Payload);
        }

        private static string OptionalKindLabel(OptionalKind kind)
        {
            return kind switch
            {
                OptionalKind.Magazine => "弹匣",
                OptionalKind.Optic => "光学瞄具",
                OptionalKind.Tactical => "战术设备",
                OptionalKind.Foregrip => "前握把",
                OptionalKind.Bipod => "两脚架",
                _ => kind.ToString()
            };
        }

        private (bool Ok, string Error, object Payload) GenerateCore(GenerateRequest req)
        {
            var cat = WorkbenchStore.Catalog;
            var weapon = cat.Items[req.WeaponTpl];
            var policy = ClassPolicies.For(weapon.ClassKey);
            if (!policy.AutoGenerate) return (false, "该类别不自动生成，仅支持手动编辑", null);
            var options = req.Options ?? new OptionsDto();
            if (options.MaxWeight.HasValue && options.MaxWeight.Value <= 0) options.MaxWeight = null;

            // 0.0.3-beta prechecks: clear errors instead of a generic "no legal build".
            var silencerReq = BuildLogic.SilencerRequirementFor(cat, req.WeaponTpl);
            if (silencerReq == SilencerRequirement.Unsolvable)
                return (false, "该武器结构无解：存在无法填满的必需槽位", null);
            if (options.Suppressor && !BuildLogic.CanReachSilencer(cat, req.WeaponTpl))
                return (false, "该武器没有兼容消音器", null);
            foreach (var kind in OptionalSlots.All)
            {
                if (!options.IsEnabled(kind)) continue;
                if (!BuildLogic.OptionalAvailable(cat, req.WeaponTpl, kind))
                    return (false, "该武器不支持可选件：" + OptionalKindLabel(kind), null);
            }

            var baseline = cat.Baseline.TryGetValue(req.WeaponTpl, out var b) ? b : new BuildNode(req.WeaponTpl);
            var baseStatsPlain = BuildLogic.Stats(cat, baseline);
            var ctx = SkillService.Context(_saveServer, req.ProfileId);
            var skills = ctx.For(req.WeaponTpl, weapon.ClassKey);
            var baseStats = BuildLogic.Stats(cat, baseline, skills, req.ApplyProfRecoil);

            var variants = new[]
            {
                (key: "balanced", label: "均衡", name: policy.BalancedName, weights: Optimizer.VariantWeights(policy, "balanced")),
                (key: "primary", label: policy.Key is "sniperRifle" or "marksmanRifle" ? "精度强化" : "控枪强化", name: policy.PrimaryName, weights: Optimizer.VariantWeights(policy, "primary")),
                (key: "agile", label: "机动轻量", name: policy.AgileName, weights: Optimizer.VariantWeights(policy, "agile"))
            };
            var proposals = new List<ProposalDto>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var baselineTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            BuildLogic.Walk(baseline, (n, _) => baselineTpls.Add(n.Tpl));
            foreach (var v in variants)
            {
                ProposalDto p = null;
                try
                {
                    p = new Optimizer(cat, req.WeaponTpl, options, baseStatsPlain, v.weights).Run(v.key, v.label, v.name);
                    if (p != null && seen.Contains(BuildLogic.Key(p.Tree)))
                    {
                        // Variants often converge on the same dominant parts. Ban one non-structural part at a time
                        // to force a genuinely different, still legal alternative.
                        var alt = new List<string>();
                        BuildLogic.Walk(p.Tree, (n, depth) => { if (depth > 0 && !baselineTpls.Contains(n.Tpl) && !alt.Contains(n.Tpl, StringComparer.OrdinalIgnoreCase)) alt.Add(n.Tpl); });
                        foreach (var ban in alt.Take(5))
                        {
                            var banned = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ban };
                            var altP = new Optimizer(cat, req.WeaponTpl, options, baseStatsPlain, v.weights, 28, banned).Run(v.key, v.label, v.name);
                            if (altP != null)
                            {
                                var altKey = BuildLogic.Key(altP.Tree);
                                if (!seen.Contains(altKey)) { p = altP; break; }
                            }
                        }
                    }
                }
                catch (Exception ex) { WorkbenchStore.Warn("生成失败 " + req.WeaponTpl + "/" + v.key + ": " + ex.Message); }
                if (p == null) continue;
                var key = BuildLogic.Key(p.Tree);
                if (!seen.Add(key)) continue;
                p.Stats = BuildLogic.Stats(cat, p.Tree, skills, req.ApplyProfRecoil);
                p.SuggestedName = WorkbenchService.SuggestName(req.WeaponTpl, p.VariantName, req.ProfileId, _saveServer);
                proposals.Add(p);
            }
            if (proposals.Count == 0)
                return (false, options.Suppressor ? "没有找到可安装消音器的合法方案（该武器可能没有兼容消音器）" : "没有找到合法方案，请放宽重量上限或检查配件数据", null);

            return (true, "", new
            {
                weaponTpl = req.WeaponTpl,
                policy,
                baseline = baseStats,
                skills = SkillSummary(skills, req.ApplyProfRecoil),
                proposals = proposals.Select(p => new
                {
                    p.Key, p.Label, p.VariantName, p.Description, p.Tree, p.Stats, p.Parts, p.SuggestedName, p.Code, p.Score
                }).ToList()
            });
        }


        // ---------- 0.0.4-alpha: gunsmith tasks (WeaponAssembly) ----------

        private static object GunsmithTaskDto(WorkbenchCatalog cat, GunsmithTask t)
        {
            var bare = cat.Baseline.TryGetValue(t.WeaponTpl, out var b) ? b : new BuildNode(t.WeaponTpl);
            var stats = BuildLogic.Stats(cat, bare);
            var checks = Gunsmith.Check(cat, bare, t.Constraints, stats);
            var wi = cat.Items[t.WeaponTpl];
            var policy = ClassPolicies.For(wi.ClassKey);
            return new
            {
                id = t.Id, questId = t.QuestId, questName = t.QuestName, variantLabel = t.VariantLabel,
                variantIndex = t.VariantIndex, variantCount = t.VariantCount,
                weaponTpl = t.WeaponTpl, weaponName = t.WeaponName, weaponShortName = wi.ShortName,
                classKey = wi.ClassKey, classLabel = policy.Label,
                constraints = t.Constraints,
                requiredItems = (t.Constraints.RequiredItems ?? new List<string>()).Select(x => new { tpl = x, name = cat.Items.TryGetValue(x, out var ri) ? ri.Name : x }).ToList(),
                requiredCategories = (t.Constraints.RequiredCategories ?? new List<string>()).Select(x => new { tpl = x, label = Gunsmith.CategoryLabel(cat, x) }).ToList(),
                baselineStats = stats, baselineChecks = checks,
                baselinePass = checks.Count(x => x.Pass), checkCount = checks.Count,
                durabilityMin = t.DurabilityMin, effectiveDistanceMin = t.EffectiveDistanceMin,
                notes = t.Notes
            };
        }

        [HttpGet("gunsmith/tasks")]
        public IActionResult GunsmithTasks()
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var cat = WorkbenchStore.Catalog;
            var tasks = cat.GunsmithTasks.Select(t => GunsmithTaskDto(cat, t)).ToList();
            return Ok(new { tasks, total = tasks.Count, quests = cat.GunsmithTasks.Select(t => t.QuestId).Distinct(StringComparer.OrdinalIgnoreCase).Count() });
        }

        private (GunsmithTask Task, string WeaponTpl, GunsmithConstraints Constraints, string Error) ResolveGunsmith(string taskId, string weaponTpl, GunsmithConstraints custom)
        {
            var cat = WorkbenchStore.Catalog;
            if (!string.IsNullOrWhiteSpace(taskId))
            {
                var task = cat.GunsmithTasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.OrdinalIgnoreCase));
                if (task == null) return (null, "", null, "枪匠任务不存在（任务数据可能已变更，请刷新）");
                return (task, task.WeaponTpl, task.Constraints, null);
            }
            if (string.IsNullOrWhiteSpace(weaponTpl) || !cat.Items.ContainsKey(weaponTpl)) return (null, "", null, "武器不存在");
            var c = (custom ?? new GunsmithConstraints()).Normalize();
            if (!c.HasAny) return (null, "", null, "至少需要一项条件");
            foreach (var tpl in c.RequiredItems)
            {
                if (!cat.Items.ContainsKey(tpl)) return (null, "", null, "指定配件不存在：" + tpl);
                if (cat.Items[tpl].ClassKey.Length > 0) return (null, "", null, "必装物品不能是武器：" + cat.Items[tpl].Name);
            }
            return (null, weaponTpl, c, null);
        }

        [HttpPost("gunsmith/solve")]
        public async Task<IActionResult> GunsmithSolve([FromBody] GunsmithSolveRequest req, CancellationToken ct)
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var cat = WorkbenchStore.Catalog;
            var resolved = ResolveGunsmith(req?.TaskId, req?.WeaponTpl, req?.Constraints);
            if (resolved.Error != null) return BadRequest(new { error = resolved.Error });
            var tpl = resolved.WeaponTpl;
            var constraints = resolved.Constraints;
            var result = await Task.Run(() => Gunsmith.Solve(cat, tpl, constraints), ct);
            object taskDto = resolved.Task != null ? GunsmithTaskDto(cat, resolved.Task) : null;
            if (!result.Found)
                return Ok(new { feasible = false, error = result.Error, task = taskDto, solution = (object)null });
            var suggested = WorkbenchService.SuggestName(tpl, "Gunsmith", req?.ProfileId ?? "", _saveServer);
            return Ok(new
            {
                feasible = result.Feasible,
                task = taskDto,
                solution = new
                {
                    feasible = result.Feasible,
                    folded = result.Folded,
                    tree = result.Tree,
                    stats = result.Stats,
                    checks = result.Checks,
                    parts = result.Parts,
                    code = result.Code,
                    suggestedName = suggested,
                    margin = result.Margin,
                    violations = result.Violations,
                    conflicts = result.Conflicts
                }
            });
        }

        [HttpPost("gunsmith/check")]
        public IActionResult GunsmithCheck([FromBody] GunsmithCheckRequest req)
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var cat = WorkbenchStore.Catalog;
            if (req == null || req.Tree == null) return BadRequest(new { error = "缺少预设树" });
            var resolved = ResolveGunsmith(req.TaskId, req.WeaponTpl, req.Constraints);
            if (resolved.Error != null) return BadRequest(new { error = resolved.Error });
            if (!string.Equals(req.Tree.Tpl ?? "", resolved.WeaponTpl, StringComparison.OrdinalIgnoreCase))
                return BadRequest(new { error = "预设树与任务武器不一致" });
            var stats = BuildLogic.Stats(cat, req.Tree);
            var checks = Gunsmith.Check(cat, req.Tree, resolved.Constraints, stats);
            return Ok(new
            {
                feasible = Gunsmith.AllPass(checks),
                checks,
                stats,
                violations = checks.Count(x => !x.Pass)
            });
        }

        [HttpGet("builds")]
        public IActionResult Builds([FromQuery] string profileId)
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            if (!WorkbenchStore.IsProfileAllowed(profileId)) return StatusCode(403, new { error = "存档不在允许列表内" });
            return Ok(new { builds = WorkbenchService.Builds(profileId, _saveServer) });
        }

        [HttpPost("builds")]
        public async Task<IActionResult> Save([FromBody] SaveBuildRequest req, CancellationToken ct)
        {
            var denied = Guard(true); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var result = await WorkbenchService.SaveAsync(req, _buildController, _saveServer, _activity, ct);
            if (!result.Ok) return BadRequest(new { error = result.Error });
            return Ok(new { ok = true, build = result.Build, backup = result.Backup });
        }

        [HttpPatch("builds/{id}")]
        public async Task<IActionResult> Rename(string id, [FromBody] RenameBuildRequest req, CancellationToken ct)
        {
            var denied = Guard(true); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var result = await WorkbenchService.RenameAsync(req?.ProfileId ?? "", id, req?.Name ?? "", _saveServer, _activity, ct);
            if (!result.Ok) return BadRequest(new { error = result.Error });
            return Ok(new { ok = true, build = result.Build, backup = result.Backup });
        }

        [HttpDelete("builds/{id}")]
        public async Task<IActionResult> Delete(string id, [FromQuery] string profileId, CancellationToken ct)
        {
            var denied = Guard(true); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            var result = await WorkbenchService.DeleteAsync(profileId ?? "", id, _saveServer, _activity, ct);
            if (!result.Ok) return BadRequest(new { error = result.Error });
            return Ok(new { ok = true, backup = result.Backup });
        }

        [HttpGet("catalog/version")]
        public IActionResult CatalogVersion()
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            return Ok(WorkbenchStore.CatalogVersion());
        }

        [HttpPost("catalog/reload")]
        public IActionResult CatalogReload()
        {
            var denied = Guard(true); if (denied != null) return denied;
            if (!WorkbenchStore.RebuildCatalog())
                return StatusCode(500, new { error = "目录重建失败：" + (WorkbenchStore.CatalogError ?? "未知错误") });
            return Ok(WorkbenchStore.CatalogVersion());
        }

        [HttpGet("self-test")]
        public IActionResult SelfTest([FromQuery] string profileId = "")
        {
            var denied = Guard(false); if (denied != null) return denied;
            var missing = EnsureCatalog(); if (missing != null) return missing;
            return Ok(Calibration.Run(WorkbenchStore.Catalog, _saveServer, profileId ?? ""));
        }

        [HttpGet("health")]
        public IActionResult Health()
        {
            var denied = Guard(false); if (denied != null) return denied;
            return Ok(new { ok = WorkbenchStore.Catalog != null, catalog = WorkbenchStore.Catalog != null, modFolder = WorkbenchStore.ModFolder });
        }
    }
}
