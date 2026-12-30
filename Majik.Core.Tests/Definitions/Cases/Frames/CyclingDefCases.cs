using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CyclingDefCase : FrameCase<CyclingDef>
{
    protected override CyclingDef Make() => new(new CostDef.Mana("{2}"));

    internal static readonly BuiltAbility FamilyMarker =
        BuiltAbility.Of<KeywordAbility>(marker => marker.Keyword, ZoneKeywords.Cycling);

    protected override Shown<BuiltAbility> Built(CyclingDef frame)
    {
        var abilities = new List<BuiltAbility> { FamilyMarker };
        if (frame.Quality.Count > 0)
            abilities.Add(BuiltAbility.Of<KeywordAbility>(marker => marker.Keyword, frame.KeywordName));
        abilities.Add(BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame));
        return Shown<BuiltAbility>.Of([.. abilities]);
    }

    private static readonly CopyReading Cycling = new("cycling bound to the copy",
        (copy, _) => copy.Abilities.OfType<ActivatedAbility>()
            .Where(ability => ability.Definition is CyclingDef
                && ability.Costs is [_, DiscardSelfCost { Cycling: true } discard]
                && ReferenceEquals(discard.Self, copy))
            .Select(ability => (object?)ActivationZone.Of(ability)));

    private static readonly CopyReading Marker = new("the Cycling keyword",
        (copy, _) => copy.HasEffectiveKeyword("Cycling") ? ["Cycling"] : [], eachOnce: true);

    private static readonly CopyReading TypecyclingMarkers = new("the typecycling keywords",
        (copy, _) => copy.ActiveEffects!.EffectiveKeywords(copy)
            .Where(keyword => ZoneKeywords.Family(keyword)?.Name == ZoneKeywords.Typecycling).Cast<object?>(),
        eachOnce: true);

    protected override Shown<CopySighting> OnACopy(CyclingDef frame)
    {
        var sightings = new List<CopySighting>
        {
            new(CopyReadings.OwnActivatedAbilities, frame),
            new(Cycling, ZoneType.Hand),
            new(Marker, "Cycling"),
        };
        if (frame.Quality.Count > 0) sightings.Add(new(TypecyclingMarkers, frame.KeywordName));
        return Shown<CopySighting>.Of([.. sightings]);
    }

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
    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new CostDef.Life(-1))];
}

internal sealed class LifeXCase : RecordCase<CostDef.LifeX>
{
    protected override CostDef.LifeX Make() => new();
}

internal sealed class LifeForCommanderIdentityCase : RecordCase<CostDef.LifeForCommanderIdentity>
{
    protected override CostDef.LifeForCommanderIdentity Make() => new();
}
