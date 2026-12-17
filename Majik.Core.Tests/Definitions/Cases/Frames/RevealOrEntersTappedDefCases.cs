using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class RevealOrEntersTappedDefCase : FrameCase<RevealOrEntersTappedDef>
{
    protected override RevealOrEntersTappedDef Make() =>
        new(Seq.Of(CardSubtype.Mountain, CardSubtype.Forest), new APlayerHasLifeAtMost(13));

    protected override Shown<BuiltAbility> Built(RevealOrEntersTappedDef frame) =>
        Shown<BuiltAbility>.Nothing("the reveal is registered as a replacement");

    protected override Shown<CopySighting> OnACopy(RevealOrEntersTappedDef frame) =>
        Shown<CopySighting>.Nothing("the copy's replacement is counted by Replacements");

    protected override int Replacements(RevealOrEntersTappedDef frame) => 1;
}
