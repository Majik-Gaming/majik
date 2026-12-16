using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CyclingDefCase : FrameCase<CyclingDef>
{
    protected override CyclingDef Make() => new(new CostDef.Mana("{2}"));

    protected override Shown<BuiltAbility> Built(CyclingDef frame) => Shown<BuiltAbility>.Of(
        BuiltAbility.Of<KeywordAbility>(marker => marker.Keyword, "Cycling"),
        BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame));

    private static readonly CopyReading Cycling = new("cycling bound to the copy",
        (copy, _) => copy.Abilities.OfType<ActivatedAbility>()
            .Where(ability => ability.Definition is CyclingDef
                && ability.Costs is [_, DiscardSelfCost { Cycling: true } discard]
                && ReferenceEquals(discard.Self, copy))
            .Select(ability => (object?)ActivationZone.Of(ability)));

    private static readonly CopyReading Marker = new("the Cycling keyword",
        (copy, _) => copy.HasEffectiveKeyword("Cycling") ? ["Cycling"] : [], eachOnce: true);

    protected override Shown<CopySighting> OnACopy(CyclingDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Cycling, ZoneType.Hand), new CopySighting(Marker, "Cycling"));

    internal override IEnumerable<object> Different() =>
    [
        new CyclingDef(new CostDef.Life(2)),
        new CyclingDef(new CostDef.Mana("{2}"), new CyclingQuality.Subtype(CardSubtype.Island)),
        new CyclingDef(new CostDef.Mana("{2}"), new CyclingQuality.Type(CardType.Land), new CyclingQuality.Supertype(CardSupertype.Basic)),
    ];
}

internal sealed class LifePriceCase : RecordCase<CostDef.Life>
{
    protected override CostDef.Life Make() => new(2);
    internal override IEnumerable<object> Different() => [new CostDef.Life(3)];
    internal override IEnumerable<Action> Refused() => [() => _ = new CostDef.Life(-1)];
}
