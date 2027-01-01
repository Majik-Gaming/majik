using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private readonly record struct RequiredPair(ContinuousEffect Effect, IDefinedEffect Data, RuleChange.RequireBlock Rule);

    private Dictionary<Permanent, List<RequiredPair>>? _anchoredBlockRequirements;
    private List<RequiredPair>? _selectedBlockRequirements;

    private void NoteBlockRequirement(ContinuousEffect effect, IDefinedEffect data, RuleChange.RequireBlock rule)
    {
        var entry = new RequiredPair(effect, data, rule);
        if (data.Anchor is { } anchor && AppliesOnlyToItsAnchor(effect, data))
        {
            _anchoredBlockRequirements ??= new(ReferenceEqualityComparer.Instance);
            if (!_anchoredBlockRequirements.TryGetValue(anchor, out var rules))
                _anchoredBlockRequirements.Add(anchor, rules = []);
            rules.Add(entry);
        }
        else
            (_selectedBlockRequirements ??= []).Add(entry);
    }

    private void ForgetBlockRequirement(ContinuousEffect effect)
    {
        if (DefinedEffects.RuleOf(effect) is not RuleChange.RequireBlock) return;
        if (effect is IDefinedEffect { Anchor: { } anchor }
            && _anchoredBlockRequirements?.TryGetValue(anchor, out var rules) == true
            && Remove(rules) && rules.Count == 0)
            _anchoredBlockRequirements.Remove(anchor);
        else if (_selectedBlockRequirements is { } selected)
            Remove(selected);

        bool Remove(List<RequiredPair> items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!ReferenceEquals(items[i].Effect, effect)) continue;
                items.RemoveAt(i);
                return true;
            }
            return false;
        }
    }

    /// <summary>CR 509.1c. Compile live membership once per rule and participant, then score each offered legal pair.
    /// The rules-free path does not allocate a matrix.</summary>
    internal int[,]? BlockRequirementWeights(IReadOnlyList<Permanent> blockers, IReadOnlyList<Permanent> attackers)
    {
        if (_anchoredBlockRequirements is not { Count: > 0 } && _selectedBlockRequirements is not { Count: > 0 })
            return null;
        return CompileBlockRequirements(blockers, attackers);
    }

    private int[,]? CompileBlockRequirements(IReadOnlyList<Permanent> blockers, IReadOnlyList<Permanent> attackers)
    {
        int[,]? weights = null;
        AddAnchored(blockers, attackers, BlockSide.Blocker);
        AddAnchored(attackers, blockers, BlockSide.Attacker);
        if (_selectedBlockRequirements is { Count: > 0 } selected)
        {
            foreach (var rule in selected)
            {
                if (!IsInForce(rule.Effect)) continue;
                var isBlocker = rule.Rule.Affected == BlockSide.Blocker;
                var subjects = isBlocker ? blockers : attackers;
                var opposites = isBlocker ? attackers : blockers;
                var matching = new List<int>();
                for (var j = 0; j < opposites.Count; j++)
                    if (MatchesOpposite(rule, opposites[j])) matching.Add(j);
                if (matching.Count == 0) continue;
                for (var i = 0; i < subjects.Count; i++)
                    if (DefinedEffects.PicksAtDeclaration(rule.Effect, this, subjects[i]))
                        foreach (var j in matching) Add(rule.Rule.Affected, i, j);
            }
        }
        return weights;

        void AddAnchored(IReadOnlyList<Permanent> subjects, IReadOnlyList<Permanent> opposites, BlockSide side)
        {
            if (_anchoredBlockRequirements is not { Count: > 0 } byAnchor) return;
            for (var i = 0; i < subjects.Count; i++)
            {
                if (!byAnchor.TryGetValue(subjects[i], out var rules)) continue;
                foreach (var rule in rules)
                {
                    if (rule.Rule.Affected != side || !IsInForce(rule.Effect)) continue;
                    for (var j = 0; j < opposites.Count; j++)
                        if (MatchesOpposite(rule, opposites[j])) Add(side, i, j);
                }
            }
        }

        void Add(BlockSide side, int subject, int opposite)
        {
            weights ??= new int[blockers.Count, attackers.Count];
            if (side == BlockSide.Blocker) weights[subject, opposite]++;
            else weights[opposite, subject]++;
        }
    }

    private bool MatchesOpposite(RequiredPair entry, Permanent opposite) =>
        (entry.Rule.Opposite is not { } named || named == opposite.Ref)
        && (entry.Rule.Filter is not { } filter
            || LiveDefinition.Matches(filter, new LiveScope(entry.Data.Anchor, entry.Data.You, this)
                { AtDeclaration = true }, opposite));
}
