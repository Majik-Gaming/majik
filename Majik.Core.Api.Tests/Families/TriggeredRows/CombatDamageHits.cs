using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The combat of the two "your creatures hit a player" events (CR 510.2): the attackers attack one opponent,
/// and the check runs once every ability has resolved.</summary>
internal static class CombatDamageHits
{
    internal static Permanent Attacker(TestGame game, Player you, string head)
    {
        var card = CardDefinition.Creature("Fixture Raider", "", 1, 4);
        if (head.Contains("artifact", StringComparison.Ordinal)) card = card.WithType(CardType.Artifact);
        if (head.Contains("flying", StringComparison.Ordinal)) card = card.WithKeyword("Flying");
        if (head.StartsWith("Whenever a Saproling ", StringComparison.Ordinal)) card = card.WithSubtype(CardSubtype.Saproling);
        var raider = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(card.Build(), you), ZoneType.Battlefield);
        raider.ClearSummoningSickness();
        return raider;
    }

    internal static async Task Attack(TestGame game, Player you, Permanent[] attackers, int happens, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, foe))]));
        Action<int>? happened = null;
        var looked = false;
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            happened = watch();
            return PriorityAction.Pass;
        });
        // Each firing resolves before priority comes back with an empty stack.
        for (var i = 0; i < happens; i++)
            game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                if (game.Services.Stack.Count == 0 && !looked)
                {
                    happened!(happens);
                    looked = true;
                }

                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(you);

        Assert.True(looked, "priority comes back once the abilities have resolved");
    }
}
