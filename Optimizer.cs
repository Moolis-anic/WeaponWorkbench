using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WeaponWorkbench
{
    public sealed class ProposalDto
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string VariantName { get; set; } = "";
        public string Description { get; set; } = "";
        public BuildNode Tree { get; set; }
        public StatsDto Stats { get; set; }
        public List<object> Parts { get; set; } = new List<object>();
        public string SuggestedName { get; set; } = "";
        public string Code { get; set; } = "";
        public double Score { get; set; }
    }

    public sealed class Optimizer
    {
        private sealed class State
        {
            public BuildNode Tree;
            public string Key;
            public StatsDto Stats;
            public ValidationResult Validation;
            public int Missing;
            public double Score;
            public bool HasSilencer;
            public bool Complete;
        }

        private readonly WorkbenchCatalog _cat;
        private readonly string _weaponTpl;
        private readonly OptionsDto _options;
        private readonly StatsDto _baseline;
        private readonly Dictionary<string, double> _weights;
        private readonly int _beamWidth;
        private readonly HashSet<string> _banned;
        private readonly double? _moaRef;
        private readonly bool _moaRefFactory;

        public Optimizer(WorkbenchCatalog cat, string weaponTpl, OptionsDto options, StatsDto baseline, Dictionary<string, double> weights, int beamWidth = 28, HashSet<string> banned = null)
        {
            _cat = cat;
            _weaponTpl = weaponTpl;
            _options = options ?? new OptionsDto();
            _baseline = baseline;
            _weights = weights;
            _beamWidth = beamWidth;
            _banned = banned ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 0.0.3-alpha: a bare baseline MOA below 0.38 is invalid; fall back to the factory preset MOA so
            // MOA still participates in optimization for weapons whose bare root COI is an artifact.
            if (baseline != null && baseline.MoaValid && baseline.Moa >= BuildLogic.MinBaselineMoa)
            {
                _moaRef = baseline.Moa;
            }
            else if (cat.Factory.TryGetValue(weaponTpl ?? "", out var factoryTree))
            {
                var fs = BuildLogic.Stats(cat, factoryTree);
                if (fs.MoaValid && fs.Moa >= BuildLogic.MinBaselineMoa)
                {
                    _moaRef = fs.Moa;
                    _moaRefFactory = true;
                }
            }
        }

        public ProposalDto Run(string key, string label, string variantName)
        {
            if (!_cat.Items.ContainsKey(_weaponTpl)) return null;
            var baselineTree = _cat.Baseline.TryGetValue(_weaponTpl, out var b) ? b.Clone() : new BuildNode(_weaponTpl);
            var start = Evaluate(baselineTree);
            if (start == null) return null;

            // Phase 1: fill every required slot in a deterministic depth-first order.
            // Starting from the bare receiver this must not depend on score, otherwise beam pruning can
            // keep shallow partial builds and never install parts that temporarily add required children.
            var beam = new List<State> { start };
            for (int step = 0; step < 64; step++)
            {
                var next = new Dictionary<string, State>(StringComparer.Ordinal);
                bool anyMissing = false;
                foreach (var state in beam)
                {
                    var slotRef = FirstUnfilledRequired(state.Tree);
                    if (slotRef == null) { next[state.Key] = state; continue; }
                    anyMissing = true;
                    foreach (var cand in BuildCandidates(state, slotRef))
                    {
                        if (cand.IsNull) continue;
                        var trial = BuildLogic.SetAt(state.Tree, slotRef.Path, slotRef.Slot.Name, cand.Node);
                        if (trial == null) continue;
                        var eval = Evaluate(trial);
                        if (eval == null) continue;
                        if (next.TryGetValue(eval.Key, out var old) && old.Score >= eval.Score) continue;
                        next[eval.Key] = eval;
                    }
                }
                if (!anyMissing || next.Count == 0) break;
                beam = next.Values
                    .OrderByDescending(x => x.Score)
                    .ThenBy(x => x.Key, StringComparer.Ordinal)
                    .Take(_beamWidth)
                    .ToList();
                if (beam.All(x => x.Missing == 0)) break;
            }

            var completeStates = beam.Where(x => x.Complete).ToList();
            if (completeStates.Count == 0) return null;

            // Phase 2: local search from the complete builds (swap parts, add/remove optional parts).
            var best = completeStates.OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).First();
            var beam2 = completeStates.OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).Take(_beamWidth).ToList();
            for (int round = 0; round < 10; round++)
            {
                var next = new Dictionary<string, State>(StringComparer.Ordinal);
                foreach (var state in beam2)
                {
                    foreach (var slotRef in BuildLogic.Slots(_cat, state.Tree))
                    {
                        var kind = OptionalSlots.Classify(slotRef.Slot.Name);
                        if (kind != OptionalKind.None && !slotRef.Slot.Required && !_options.IsEnabled(kind)) continue;
                        if (slotRef.Slot.Name.StartsWith("mod_silencer", StringComparison.OrdinalIgnoreCase) && !slotRef.Slot.Required && !_options.Suppressor) continue;

                        foreach (var cand in BuildCandidates(state, slotRef))
                        {
                            var trial = BuildLogic.SetAt(state.Tree, slotRef.Path, slotRef.Slot.Name, cand.Node);
                            if (trial == null) continue;
                            var eval = Evaluate(trial);
                            if (eval == null) continue;
                            if (next.TryGetValue(eval.Key, out var old) && old.Score >= eval.Score) continue;
                            next[eval.Key] = eval;
                        }
                    }
                }
                if (next.Count == 0) break;
                var ranked = next.Values
                    .OrderByDescending(x => x.Score)
                    .ThenBy(x => x.Key, StringComparer.Ordinal)
                    .Take(_beamWidth)
                    .ToList();
                beam2 = ranked;
                var topComplete = ranked.Where(x => x.Complete).OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).FirstOrDefault();
                if (topComplete != null && topComplete.Score > best.Score + 1e-9) best = topComplete;
            }

            var stats = best.Stats;
            var parts = BuildLogic.Parts(_cat, best.Tree);
            var desc = Describe(stats);
            return new ProposalDto
            {
                Key = key,
                Label = label,
                VariantName = variantName,
                Description = desc,
                Tree = best.Tree,
                Stats = stats,
                Parts = parts,
                Code = WeaponCodec.Encode(_cat, best.Tree),
                Score = Math.Round(best.Score, 4)
            };
        }

        private SlotRef FirstUnfilledRequired(BuildNode root)
        {
            SlotRef Find(BuildNode node, List<string> path)
            {
                if (node == null || !_cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return null;
                foreach (var slot in item.Slots)
                {
                    node.Mods.TryGetValue(slot.Name, out var child);
                    if (child == null && slot.Required)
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

        private sealed class Candidate
        {
            public BuildNode Node;
            public bool IsNull;
            public double Heuristic;
            public bool Unlocks;
        }

        private List<Candidate> BuildCandidates(State state, SlotRef slotRef)
        {
            var result = new List<Candidate>();
            var currentTpl = slotRef.Current?.Tpl;
            var kind = OptionalSlots.Classify(slotRef.Slot.Name);
            var isOptional = kind != OptionalKind.None && !slotRef.Slot.Required;
            var canBeEmpty = isOptional && _options.IsEnabled(kind);

            if (canBeEmpty && slotRef.Current != null)
            {
                // Try removing the optional part; this is how "default empty" is preserved while allowing an on/off choice.
                var trial = BuildLogic.SetAt(state.Tree, slotRef.Path, slotRef.Slot.Name, null);
                if (trial != null)
                {
                    var eval = Evaluate(trial);
                    if (eval != null) result.Add(new Candidate { Node = null, IsNull = true, Heuristic = eval.Score, Unlocks = false });
                }
            }

            foreach (var tpl in slotRef.Slot.Allowed)
            {
                if (string.Equals(tpl, currentTpl, StringComparison.OrdinalIgnoreCase)) continue;
                if (slotRef.Slot.Excluded.Contains(tpl)) continue;
                if (!_cat.Items.TryGetValue(tpl, out var item)) continue;
                if (item.ClassKey.Length > 0) continue;
                bool forcedSilencerSlot = BuildLogic.IsForcedSilencerSlot(_cat, slotRef.Slot);
                if (item.IsSilencer && !_options.Suppressor && !forcedSilencerSlot) continue;
                if (item.Suspicious) continue;
                if (_banned.Contains(tpl)) continue;
                if (isOptional && !_options.IsEnabled(kind)) continue;

                var trial = BuildLogic.SetAt(state.Tree, slotRef.Path, slotRef.Slot.Name, new BuildNode(tpl));
                if (trial == null) continue;
                var eval = Evaluate(trial);
                if (eval == null) continue;
                bool unlocks = item.Slots.Count > 0;
                // Prefer candidates that are complete or close to complete; missing required slots are already penalised in Score.
                result.Add(new Candidate { Node = new BuildNode(tpl), IsNull = false, Heuristic = eval.Score, Unlocks = unlocks });
            }

            if (result.Count == 0) return result;

            var keep = new List<Candidate>();
            // Keep the best overall candidates, plus a few slot-opening candidates (adapters, handguards, mounts).
            foreach (var c in result.Where(x => !x.IsNull).OrderByDescending(x => x.Heuristic).Take(8)) keep.Add(c);
            foreach (var c in result.Where(x => !x.IsNull && x.Unlocks).OrderByDescending(x => x.Heuristic).Take(5)) if (!keep.Contains(c)) keep.Add(c);
            if (_options.Suppressor && slotRef.Slot.Name.StartsWith("mod_muzzle", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var c in result.Where(x => !x.IsNull && _cat.Items.TryGetValue(x.Node.Tpl, out var it) && it.IsSilencer).OrderByDescending(x => x.Heuristic).Take(3))
                    if (!keep.Contains(c)) keep.Add(c);
            }
            foreach (var c in result.Where(x => x.IsNull)) keep.Add(c);
            return keep;
        }

        private State Evaluate(BuildNode tree)
        {
            var stats = BuildLogic.Stats(_cat, tree);
            if (_options.MaxWeight.HasValue && stats.Weight > _options.MaxWeight.Value + 1e-9) return null;
            var v = BuildLogic.Validate(_cat, tree, _weaponTpl, _options, true);
            if (v.Errors.Count > 0) return null;
            var hasSil = BuildLogic.HasSilencer(_cat, tree);
            bool suppressorOk = !_options.Suppressor || hasSil;
            bool complete = v.MissingRequired.Count == 0 && v.OptionalViolations.Count == 0 && suppressorOk;
            double score = WeightedScore(stats)
                           - v.MissingRequired.Count * 1.5
                           - v.OptionalViolations.Count * 1.5
                           - (suppressorOk ? 0 : 0.25);
            return new State
            {
                Tree = tree,
                Key = BuildLogic.Key(tree),
                Stats = stats,
                Validation = v,
                Missing = v.MissingRequired.Count,
                Score = score,
                HasSilencer = hasSil,
                Complete = complete
            };
        }

        private double WeightedScore(StatsDto s)
        {
            var b = _baseline;
            double rec = 0.65 * ((b.Vertical - s.Vertical) / Math.Max(1.0, b.Vertical))
                       + 0.35 * ((b.Horizontal - s.Horizontal) / Math.Max(1.0, b.Horizontal));
            double erg = (s.Ergo - b.Ergo) / Math.Max(1.0, b.Ergo);
            double moa = 0;
            if (_moaRef.HasValue && s.MoaValid)
                moa = (_moaRef.Value - s.Moa) / Math.Max(BuildLogic.MinBaselineMoa, _moaRef.Value);
            double weight = (b.Weight - s.Weight) / Math.Max(0.1, b.Weight);
            double sum = _weights.TryGetValue("recoil", out var wr) ? wr * rec : 0;
            sum += _weights.TryGetValue("ergo", out var we) ? we * erg : 0;
            sum += _weights.TryGetValue("moa", out var wm) ? wm * moa : 0;
            sum += _weights.TryGetValue("weight", out var ww) ? ww * weight : 0;
            return sum / 100.0;
        }

        private string Describe(StatsDto s)
        {
            var b = _baseline;
            double recPct = (s.Vertical + s.Horizontal * 0.35) / Math.Max(1.0, b.Vertical + b.Horizontal * 0.35) - 1.0;
            double erg = s.Ergo - b.Ergo;
            double wt = s.Weight - b.Weight;
            string moaText = "";
            if (_moaRef.HasValue && s.MoaValid)
            {
                double moaPct = s.Moa / Math.Max(BuildLogic.MinBaselineMoa, _moaRef.Value) - 1.0;
                moaText = " · " + (_moaRefFactory ? "MOA(原厂) " : "MOA ") + moaPct.ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture) + "%";
            }
            return string.Format(CultureInfo.InvariantCulture,
                "相对裸枪：后坐 {0:+0.0;-0.0;0}% · 人机 {1:+0.0;-0.0;0}{2} · 重量 {3:+0.00;-0.00;0.00}kg",
                recPct * 100.0, erg, moaText, wt);
        }

        public static Dictionary<string, double> VariantWeights(ClassPolicy policy, string variant)
        {
            double r = policy.Recoil, e = policy.Ergo, m = policy.Moa, w = policy.Weight;
            bool moaPrimary = string.Equals(policy.Key, "sniperRifle", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(policy.Key, "marksmanRifle", StringComparison.OrdinalIgnoreCase);
            if (variant == "primary")
            {
                if (moaPrimary) { m *= 1.35; r *= 0.85; e *= 0.85; w *= 0.85; }
                else { r *= 1.35; e *= 0.85; m *= 0.85; w *= 0.85; }
            }
            else if (variant == "agile")
            {
                e *= 1.50; w *= 1.50; r *= 0.75; m *= 0.75;
            }
            return new Dictionary<string, double> { ["recoil"] = r, ["ergo"] = e, ["moa"] = m, ["weight"] = w };
        }
    }
}
