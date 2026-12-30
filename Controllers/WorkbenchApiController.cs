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
                version = "0.0.2-preview",
                maxNameLength = WorkbenchStore.MaxNameLength,
                profiles,
                classes,
                stats = new { weapons = cat.Weapons.Count, items = cat.Items.Count, factoryPresets = cat.Factory.Count(x => cat.Items.ContainsKey(x.Key) && x.Value.Mods.Count > 0) },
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
            var list = new List<object>();
            foreach (var tpl in cat.Weapons)
            {
                var item = cat.Items[tpl];
                var policy = ClassPolicies.For(item.ClassKey);
                var baseline = cat.Baseline.TryGetValue(tpl, out var b) ? b : new BuildNode(tpl);
                var skills = ctx.For(tpl, item.ClassKey);
                var stats = BuildLogic.Stats(cat, baseline, skills, false);
                list.Add(new
                {
                    tpl = item.Tpl, name = item.Name, shortName = item.ShortName, classKey = item.ClassKey,
                    classLabel = policy.Label, caliber = item.Caliber.Replace("Caliber", ""), rpm = item.Rpm,
                    fireModes = item.FireModes, rpmApplies = ClassPolicies.RpmApplies(item.ClassKey, item.FireModes),
                    stats, profKey = skills.ProfKey, profLabel = skills.ProfLabel, profLevel = skills.ProfLevel,
                    recommendScore = cat.RecommendScore.TryGetValue(tpl, out var s) ? s : (double?)null,
                    recommendRank = cat.RecommendRank.TryGetValue(tpl, out var r) ? r : (int?)null,
                    auto = policy.AutoGenerate, hasFactory = cat.Factory.TryGetValue(tpl, out var f) && f.Mods.Count > 0
                });
            }
            return Ok(new { weapons = list, profileId });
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
                    coi = it.Coi, velocity = it.Velocity, silencer = it.IsSilencer, classKey = it.ClassKey,
                    slots = it.Slots.Select(s => new { name = s.Name, required = s.Required, allowed = s.Allowed, excluded = s.Excluded.ToArray() }).ToList()
                });
            }
            return Ok(new
            {
                weapon = new { tpl = weapon.Tpl, name = weapon.Name, shortName = weapon.ShortName, enShortName = weapon.EnShortName, classKey = weapon.ClassKey, classLabel = policy.Label, caliber = weapon.Caliber.Replace("Caliber", ""), rpm = weapon.Rpm, fireModes = weapon.FireModes, rpmApplies = ClassPolicies.RpmApplies(weapon.ClassKey, weapon.FireModes), defaultAmmo = weapon.DefaultAmmo, factoryFoldable = weapon.FactoryFoldable },
                policy,
                factory,
                baseline,
                baselineStats = BuildLogic.Stats(cat, baseline, skills, false),
                factoryStats = BuildLogic.Stats(cat, factory, skills, false),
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
            foreach (var kind in OptionalSlots.All) optional[kind.ToString().ToLowerInvariant()] = BuildLogicHasOptional(cat, req.Tree, kind);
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

        private static bool BuildLogicHasOptional(WorkbenchCatalog cat, BuildNode tree, OptionalKind kind)
        {
            bool found = false;
            void Visit(BuildNode node)
            {
                if (node == null || !cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                foreach (var kv in node.Mods)
                {
                    if (OptionalSlots.Classify(kv.Key) == kind) found = true;
                    Visit(kv.Value);
                }
            }
            Visit(tree);
            return found;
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

        private (bool Ok, string Error, object Payload) GenerateCore(GenerateRequest req)
        {
            var cat = WorkbenchStore.Catalog;
            var weapon = cat.Items[req.WeaponTpl];
            var policy = ClassPolicies.For(weapon.ClassKey);
            if (!policy.AutoGenerate) return (false, "该类别不自动生成，仅支持手动编辑", null);
            var options = req.Options ?? new OptionsDto();
            if (options.MaxWeight.HasValue && options.MaxWeight.Value <= 0) options.MaxWeight = null;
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
                            if (altP != null && seen.Add(BuildLogic.Key(altP.Tree))) { p = altP; break; }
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
