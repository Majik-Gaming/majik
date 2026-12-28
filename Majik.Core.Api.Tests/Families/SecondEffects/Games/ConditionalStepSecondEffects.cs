using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ConditionalStepSecondEffects : ISecondEffectGames
{
    private const string Card = "Fevered Visions";
    private const string Citation = "family:triggered(watched-event;At the beginning of each player's end step^ "
        + "that player draws a card. If the player is your opponent and has four or more cards in hand^ ~ deals 2 damage to that player.)";

    public IEnumerable<SecondEffectGame> Games
    {
        get
        {
            var frame = RequiredCard.Definition(Card).Faces[0].Abilities.OfType<TriggeredAbilityDef>().Single();
            var branch = ((EffectDef.Instructions)frame.Effect).Steps[1];
            yield return new(new("triggered", "operand/step player's hand", "draw replacement", ReadTime.Resolve),
                Card, Citation, "ability[0].Effect.Steps[1]", branch, typeof(ConditionalStepInAGameTests),
                nameof(ConditionalStepInAGameTests.TheCheckUsesTheHandAfterTheDrawReplacement),
                [2, 3, true, 2], ["Stinkweed Imp"]);
        }
    }
}
