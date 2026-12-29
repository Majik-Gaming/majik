using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TokenCreationReplacementDefCase : FrameCase<TokenCreationReplacementDef>
{
    protected override TokenCreationReplacementDef Make() => new(TokenCreationWording.UnderYourControl, Multiplier: 2);
    protected override Shown<BuiltAbility> Built(TokenCreationReplacementDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(TokenCreationReplacementDef frame) =>
        Shown<CopySighting>.Nothing("the copy gets its own replacement, counted by Replacements");
    protected override int Replacements(TokenCreationReplacementDef frame) => 1;
}
