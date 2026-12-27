using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class RepeatThisTurnSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(InstructionSpellFamily.FamilyName, "source/delayed registration", "last known information", ReadTime.Event),
            RepeatThisTurnSpellGame.Card,
            $"family:{InstructionSpellFamily.FamilyName}({RepeatThisTurnSpellGame.Partition};{RepeatThisTurnSpellGame.Instruction.Replace(",", "%2C", StringComparison.Ordinal)})",
            "spell.Effect", new EffectDef.RepeatThisTurn(new TriggeredAbilityDef(
                new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)),
                new EffectDef.Draw(QuantityDef.Of(1)))), typeof(TurnScopedTriggerInAGameTests),
            nameof(TurnScopedTriggerInAGameTests.TwoResolutionsEachDrawForEveryLaterCreatureCast),
            [4], ["Reverberate", "Spectral Sailor"]),
    ];
}
