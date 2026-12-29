using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuotedAbilityDefCase : FrameCase<QuotedAbilityDef>
{
    protected override QuotedAbilityDef Make() =>
        new(Seq.Of<AbilityDef>(new AbilityDef.Keyword(CombatAbilities.CantBlock)), TokenQuoteJoin.With,
            TokenQuoteReference.Token);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Join = TokenQuoteJoin.ItHas },
        Make() with { Abilities = Seq.Of<AbilityDef>(new AbilityDef.Keyword(CombatAbilities.Unblockable)) },
    ];

    protected override Shown<BuiltAbility> Built(QuotedAbilityDef frame) =>
        Shown<BuiltAbility>.NoGeneratedCardYet("the frame is inside the token creation effect, rather than on the card");

    protected override Shown<CopySighting> OnACopy(QuotedAbilityDef frame) =>
        Shown<CopySighting>.NoGeneratedCardYet("the generated card creates the bearer; the token games copy that bearer");
}
