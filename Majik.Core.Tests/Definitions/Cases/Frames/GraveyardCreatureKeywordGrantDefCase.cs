using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardCreatureKeywordGrantDefCase : FrameCase<GraveyardCreatureKeywordGrantDef>
{
    protected override GraveyardCreatureKeywordGrantDef Make() => new(CardSubtype.Mountain, "Haste");

    protected override Shown<BuiltAbility> Built(GraveyardCreatureKeywordGrantDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(GraveyardCreatureKeywordGrantDef frame) =>
        Shown<CopySighting>.Nothing("CR 113.6b, 400.7: the copied battlefield object cannot use a graveyard static ability");
}
