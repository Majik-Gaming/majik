using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

/// <summary>
/// CR 611.3a — what must be true for an object to have the abilities printed under a condition: max speed
/// (CR 702.178a), a station symbol (CR 722.2), a level symbol (CR 711.2) or a keyword's price paid for it
/// (CR 702.109a, 702.152a). Each ability under it is a <see cref="ConditionalSelfGrant"/>.
/// </summary>
/// <param name="Holds">Asked of the permanent that prints the condition.</param>
/// <param name="Reads">The mutations that can change the answer.</param>
/// <param name="Keyword">The keyword the printed object has while the condition is not met; null for none.</param>
/// <param name="Name">What the grant is called when it has no text of its own.</param>
/// <param name="Prefix">What the printed line says before the ability's text.</param>
/// <param name="StartsAt">The layer the grant starts in: 4 for the abilities under a creature symbol, which belong to
/// the effect that started there (CR 613.6); 6 for every other.</param>
/// <param name="Printed">The frame a face registration under this condition records as printed.</param>
internal sealed record AbilityCondition(
    Func<Permanent, bool> Holds,
    GrantMutation Reads,
    string? Keyword,
    string Name,
    string Prefix,
    Layer StartsAt,
    Func<FrameDef, FrameDef> Printed)
{
    internal ConditionalSelfGrant Grant(IAbility ability, string? printed = null)
    {
        var child = GrantedText(printed) ?? (ability switch
        {
            ActivatedAbility activation => activation.Label,
            KeywordAbility keyword => keyword.Description,
            GraveyardCastPermissionDef.GraveyardCastPermission => GraveyardCastPermissionDef.Wording,
            _ => null,
        });
        return new(ability, Holds, Keyword, printed ?? (child is null ? Name : Prefix + child), child)
        {
            Reads = Reads,
            IsUnderOwnSymbol = IsSymbol,
            StartsAt = StartsAt,
            ChargeThreshold = ChargeThreshold,
            ConditionFilter = ConditionFilter,
        };
    }

    internal string? GrantedText(string? printed) =>
        printed?.StartsWith(Prefix, StringComparison.Ordinal) == true ? printed[Prefix.Length..] : null;

    /// <summary>"N+ | …" (CR 722.2a); <paramref name="creature"/> for the symbol with the power and toughness box.</summary>
    internal static AbilityCondition ChargeCounters(int counters, bool creature) => new(
        new ChargeGate(counters).Holds,
        GrantMutation.Counters,
        Keyword: null,
        Name: $"{counters}+",
        Prefix: $"{counters}+ | ",
        StartsAt: creature ? Layer.Type : Layer.Abilities,
        Printed: frame => new StationSymbolDef(counters, Seq.Of<Layers.AbilityDef>(frame)))
    {
        ChargeThreshold = counters,
        ConditionFilter = ObjectFilter.SourceHasCounters(CounterType.Charge, counters),
    };

    // CR 711.2. The same inclusive range is read during the layer pass and during mana payment.
    internal static AbilityCondition LevelCounters(LevelBandActivation symbol) => new(
        symbol.Holds, GrantMutation.Counters, Keyword: null, Name: symbol.Label, Prefix: "",
        StartsAt: Layer.Abilities, Printed: frame => symbol with { Abilities = Seq.Of<AbilityDef>(frame) })
    {
        ConditionFilter = symbol.InBand,
    };

    // "As long as that price was paid, it has …": no symbol on the card, and no face is registered under it.
    internal static AbilityCondition PaidPrice(Costs.AlternativePriceKeyword keyword) => new(
        bearer => bearer.PricePaid == keyword, GrantMutation.All, Keyword: null, Name: keyword.ToString(),
        Prefix: $"{keyword}: ", StartsAt: Layer.Abilities, Printed: static frame => frame)
    {
        IsSymbol = false,
        ConditionFilter = new ObjectFilter.PricePaidWas(keyword),
    };

    private bool IsSymbol { get; init; } = true;
    private int? ChargeThreshold { get; init; }
    /// <summary>The same test as data for the live and projected layer passes. Required: the filter says what
    /// a payment can change (<see cref="ManaRead.InputsOf"/>), and a callback alone says nothing.</summary>
    internal required ObjectFilter ConditionFilter { get; init; }

    private sealed record ChargeGate(int Count)
    {
        internal bool Holds(Permanent source) => source.Counters.Count(CounterType.Charge) >= Count;
    }
}
