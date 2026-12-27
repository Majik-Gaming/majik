using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CommanderChoiceRedrawSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(CommanderChoiceSpellFamily.FamilyName, "operand/graveyard flashback grant", "cost increase", ReadTime.Pay),
            CommanderChoiceRedrawInAGameTests.Will,
            "family:commander-choice-spell(commander;spell-instruction~Each player may discard their hand and draw five cards|"
            + "spell-instruction~Each instant and sorcery card in your graveyard gains flashback until end of turn. The flashback cost is equal to its mana cost)",
            "spell.Effect.Modes[1].Effect", new EffectDef.GrantGraveyardFlashback(),
            typeof(CommanderChoiceRedrawInAGameTests),
            nameof(CommanderChoiceRedrawInAGameTests.AStolenCommanderAllowsBothModes_AndDiscardedSpellsGetFlashback),
            [2], [CommanderChoiceRedrawInAGameTests.Tax, CommanderChoiceRedrawInAGameTests.Instant]),
    ];
}
