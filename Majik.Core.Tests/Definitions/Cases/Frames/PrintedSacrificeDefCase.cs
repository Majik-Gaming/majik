using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PrintedSacrificeDefCase : FrameCase<PrintedSacrificeDef>
{
    protected override PrintedSacrificeDef Make() => new(PrintedSacrificeCostFamily.CostOf("a nonland permanent")!);

    protected override Shown<BuiltAbility> Built(PrintedSacrificeDef frame) =>
        Shown<BuiltAbility>.Nothing("CR 118.8: the spell resolver binds the required payment from the face.");

    private static readonly CopyReading PrintedCost = new("its printed additional sacrifice cost",
        (copy, _) => CopyEffects.CopiableValuesOf(copy).Spec.Faces is { } faces
            ? faces.Faces.SelectMany(face => face.Abilities).OfType<PrintedSacrificeDef>().Select(frame => (object)frame.Cost)
            : []);

    protected override Shown<CopySighting> OnACopy(PrintedSacrificeDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(PrintedCost, frame.Cost));
}
