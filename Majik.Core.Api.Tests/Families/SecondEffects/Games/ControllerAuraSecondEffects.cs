using Majik.Core.CardText.Families;
using static Majik.Core.Api.Tests.Families.ControllerCreatureAuraInAGameTests;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ControllerAuraSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:enchant-creature(creature you control)";
    private static readonly EnchantCreatureFamily.EnchantCreatureDef Operation =
        new(EnchantCreatureFamily.Host.CreatureYouControl);

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(EnchantCreatureFamily.FamilyName, "target/enchant host", "Controller", ReadTime.Resolve),
            Knowledge, Citation, "ability[0]", Operation, typeof(ControllerCreatureAuraInAGameTests),
            nameof(ControllerCreatureAuraInAGameTests.TheCartoucheDoesNotEnterOrDrawWhenItsTargetIsStolen), [true], [Bear]),
        new(new(EnchantCreatureFamily.FamilyName, "operand/attachment", "Controller", ReadTime.PreCheck),
            Knowledge, Citation, "ability[0]", Operation, typeof(ControllerCreatureAuraInAGameTests),
            nameof(ControllerCreatureAuraInAGameTests.TheNextStateBasedCheckUsesBothCurrentControllers), [true, false], [Bear, OtherAura]),
    ];
}
