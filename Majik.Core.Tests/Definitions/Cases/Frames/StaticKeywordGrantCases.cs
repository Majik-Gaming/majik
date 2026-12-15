using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in StaticKeywordGrant (#6085, PR B).</summary>
internal static class StaticKeywordGrantCases
{
    internal sealed class StaticKeywordGrantCase : FrameCase<StaticKeywordGrant>
    {
        protected override StaticKeywordGrant Make() => new StaticKeywordGrant(ObjectFilter.Is(CardType.Creature), "Vigilance");

        // CR 611.3a: one removable static ability, and a live grant of the keyword (CR 613.1f).
        protected override Shown<BuiltAbility> Built(StaticKeywordGrant frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(StaticKeywordGrant frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveAbilityGrants, new AbilityDef.Keyword(frame.KeywordName)));
    }
}
