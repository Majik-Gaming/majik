using Majik.Core.Effects;
using Majik.Core.Counters;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 614.1c, 614.12, 707.5, 707.9 — "You may have [this] enter [tapped] as a copy of [kind] [where][, except ...]".
/// What may be copied and the copiable exceptions are data. <paramref name="Origin"/> is the card whose text holds the
/// line: it identifies the replacement when a copy carries it (CR 614.5, 707.2).
/// </summary>
/// <param name="Origin">The printed name of the card.</param>
/// <param name="Zone">The battlefield, or a graveyard.</param>
/// <param name="From">Whose.</param>
/// <param name="AnyOf">The kinds named; one is enough.</param>
/// <param name="Except">The exceptions, or null for none.</param>
/// <param name="EntersTapped">"Enter tapped as a copy".</param>
internal sealed record EntersAsCopyDef(
    string Origin,
    ZoneType Zone,
    CopyFrom From,
    Seq<CopyKind> AnyOf,
    CopyExceptionsDef? Except = null,
    bool EntersTapped = false) : FrameDef
{
    public ObjectFilter? Filter { get; init; }
    public int? MinimumPower { get; init; }
    public bool UntilEndOfTurn { get; init; }
    public bool RequiresAttack { get; init; }
    public bool AtMostManaSpent { get; init; }
    public bool PlusOneCounterIfCreature { get; init; }
    public bool LoyaltyCounterIfPlaneswalker { get; init; }
    public CounterType? CounterIfOwnDonor { get; init; }
    public bool CopyDonorCounters { get; init; }
    public Seq<EntryCounterDef> EntryCounters { get; init; }

    public Seq<CopyKind> AnyOf { get; } = AnyOf.Count > 0
        ? AnyOf : throw new ArgumentException("A copy line names what it may copy.", nameof(AnyOf));

    internal EntersAsCopy ToRule() => new(
            new CopySources(Zone, From, [.. AnyOf]) { Filter = Filter, MinimumPower = MinimumPower, AtMostManaSpent = AtMostManaSpent },
            Except?.ToExceptions() ?? new CopyExceptions(),
            EntersTapped, PlusOneCounterIfCreature, LoyaltyCounterIfPlaneswalker)
        {
            RequiresAttack = RequiresAttack,
            UntilEndOfTurn = UntilEndOfTurn,
            CounterIfOwnDonor = CounterIfOwnDonor,
            CopyDonorCounters = CopyDonorCounters,
            EntryCounters = EntryCounters,
        };

    internal override void Materialize(FrameBuildContext context) => Register(context, ToRule(), Origin);

    /// <summary>CR 614.12. Every definition's copy entry registers the same replacement.</summary>
    private static void Register(FrameBuildContext context, EntersAsCopy rule, string origin)
    {
        var services = context.Build.Services;
        context.Replace(new EntersAsCopyReplacement(context.Card, rule, services.Effects, services.Replacements, origin));
    }
}
