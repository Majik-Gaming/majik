using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PrintedSacrificeDefCase : FrameCase<PrintedSacrificeDef>
{
    protected override PrintedSacrificeDef Make() => new(PrintedSacrificeCostFamily.CostOf("a nonland permanent")!);

    protected override Shown<BuiltAbility> Built(PrintedSacrificeDef frame) =>
        Shown<BuiltAbility>.Nothing("CR 118.8: the spell resolver binds the required payment from the face.");

    protected override Shown<CopySighting> OnACopy(PrintedSacrificeDef frame) =>
        Shown<CopySighting>.NoGeneratedCardYet("No generated permanent has this cast cost. CR 707.10 does not cast a spell copy.");
}
