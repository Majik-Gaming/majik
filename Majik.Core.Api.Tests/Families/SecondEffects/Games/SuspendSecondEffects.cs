using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class SuspendSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("cost increase", ReadTime.Pay, nameof(SuspendTriggerStackInAGameTests.TheCastPaysTheTaxAndCanBeCancelledAtTargets),
            false, "Thalia, Guardian of Thraben"),
        Game("stack interaction", ReadTime.Resolve, nameof(SuspendTriggerStackInAGameTests.TalesEndCanCounterEitherAbility),
            true, "Tale's End"),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string method, bool row, string helper) =>
        new(new(SuspendKeywordFamily.FamilyName, "source/suspend cast", property, time), "Rift Bolt",
            "family:suspend-keyword(1—{R})", "ability[0]", new SuspendDef(1, "{R}"),
            typeof(SuspendTriggerStackInAGameTests), method, [row], ["Mountain", helper]);
}
