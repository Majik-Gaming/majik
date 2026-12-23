using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.CardData;

/// <summary>Optional construction evidence, scoped to the verification flow.
/// Nothing is stored on cards, abilities or games.</summary>
internal sealed class ConstructionAudit
{
    internal static ConstructionAudit? Current => EngineDiagnostics.Construction;

    private readonly Dictionary<ICard, string> _routes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IEffect, (ICard Source, EffectDef Input)> _jsonEffects = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ICost, CostDef> _jsonCosts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TargetRequest, TargetSpec> _jsonTargets = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ActivatedAbility, JsonActivation> _jsonActivations = new(ReferenceEqualityComparer.Instance);

    internal Action<ICard>? BuiltForGame { get; private init; }

    /// <summary>An audit opened inside another still tells the outer one which cards were built.</summary>
    internal static IDisposable Begin(Action<ICard>? builtForGame = null) =>
        EngineDiagnostics.ObserveConstruction(new ConstructionAudit { BuiltForGame = Current?.BuiltForGame + builtForGame });

    internal void RecordRoute(ICard? card, string route)
    {
        if (card is not null) _routes.TryAdd(card, route);
    }

    internal string RouteOf(ICard card) => _routes.GetValueOrDefault(card, "text binder");

    internal void RecordJsonEffect(IEffect effect, ICard source, EffectDef input) => _jsonEffects.Add(effect, (source, input));

    internal void RecordJsonCost(ICost cost, CostDef input) => _jsonCosts.Add(cost, input);

    internal void RecordJsonTarget(TargetRequest request, TargetSpec input) => _jsonTargets.Add(request, input);

    internal void RecordJsonActivation(ActivatedAbility ability, IReadOnlyList<ICost> costs,
        IReadOnlyList<IEffect> effects, IReadOnlyList<TargetRequest> requests, bool sorcerySpeed)
    {
        if (effects is not [var effect] || !_jsonEffects.TryGetValue(effect, out var input)
            || !ReferenceEquals(ability.Source, input.Source)) return;
        var parts = new List<CostDef>(costs.Count);
        foreach (var cost in costs)
        {
            if (!_jsonCosts.TryGetValue(cost, out var part)) return;
            parts.Add(part);
        }
        var targets = new List<TargetSpec>(requests.Count);
        foreach (var request in requests)
        {
            if (!_jsonTargets.TryGetValue(request, out var target)) return;
            targets.Add(target);
        }
        var timing = sorcerySpeed ? TimingDef.Sorcery : TimingDef.AnyTime;
        var definition = new ActivatedAbilityDef(new Seq<CostDef>(parts), new Seq<TargetSpec>(targets), input.Input, timing);
        _jsonActivations.Add(ability, new JsonActivation(definition, effect, new Seq<TargetRequest>(requests)));
    }

    internal JsonActivation? JsonInput(ActivatedAbility ability) => _jsonActivations.GetValueOrDefault(ability);

    internal sealed record JsonActivation(ActivatedAbilityDef Definition, IEffect Instance, Seq<TargetRequest> Requests);

}
