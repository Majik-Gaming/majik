using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CastWayDefCase : FrameCase<CastWayDef>
{
    protected override CastWayDef Make() => new(CastCostRows.ReadRequired("sacrifice a nonland permanent"));

    internal override IEnumerable<object> Different() =>
        [new CastWayDef(CastCostRows.ReadRequired("discard a card"), ZoneType.Graveyard, ExileOnExit: true, CastKeyword: "Jump-start"),
         new CastWayDef(new([new CostDef.Mana("{2}{W}")]), ZoneType.Graveyard)];

    protected override Shown<BuiltAbility> Built(CastWayDef frame) => frame.CastKeyword is { } keyword
        ? Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => marker.Keyword, keyword))
        : Shown<BuiltAbility>.Nothing("CR 118.8: the spell resolver binds the required payment from the face.");

    private static readonly CopyReading Costs = new("its printed additional costs",
        (copy, _) => CopyEffects.CopiableValuesOf(copy).Spec.Faces is { } faces
            ? faces.Faces.SelectMany(face => face.Abilities).OfType<CastWayDef>().Select(frame => (object)frame.Costs)
            : []);

    protected override Shown<CopySighting> OnACopy(CastWayDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Costs, frame.Costs));
}
