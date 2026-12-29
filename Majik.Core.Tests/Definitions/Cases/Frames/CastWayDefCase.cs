using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CastWayDefCase : FrameCase<CastWayDef>
{
    protected override CastWayDef Make() => new(CastCostRows.ReadRequired("sacrifice a nonland permanent"));

    protected override Shown<BuiltAbility> Built(CastWayDef frame) =>
        Shown<BuiltAbility>.Nothing("CR 118.8: the spell resolver binds the required payment from the face.");

    private static readonly CopyReading Costs = new("its printed additional costs",
        (copy, _) => CopyEffects.CopiableValuesOf(copy).Spec.Faces is { } faces
            ? faces.Faces.SelectMany(face => face.Abilities).OfType<CastWayDef>().Select(frame => (object)frame.Costs)
            : []);

    protected override Shown<CopySighting> OnACopy(CastWayDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Costs, frame.Costs));
}
