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
    internal static Permanent Attacker(TestGame game, Player you, string head, int power = 1)
    {
        var card = CardDefinition.Creature("Fixture Raider", "", power, 4);
        if (head.Contains("artifact", StringComparison.Ordinal)) card = card.WithType(CardType.Artifact);
        if (head.Contains("flying", StringComparison.Ordinal)) card = card.WithKeyword("Flying");
        if (head.Contains("with deathtouch", StringComparison.Ordinal)) card.WithKeyword("Deathtouch");
        const string prefix = "Whenever a ";
        var subjectEnd = head.IndexOf(" you control deals ", StringComparison.Ordinal);
        if (head.StartsWith(prefix, StringComparison.Ordinal) && subjectEnd > prefix.Length
            && Enum.TryParse<CardSubtype>(head.AsSpan(prefix.Length, subjectEnd - prefix.Length), out var subtype))
            card.WithSubtype(subtype);
        var raider = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(card.Build(), you), ZoneType.Battlefield);
        raider.ClearSummoningSickness();
        return raider;
    }

    internal static async Task<Permanent> Battle(TestGame game, Player you)
    {
        var protector = game.Players.Last(seat => seat != you);
        game.Script(you).QueueChoice(_ => [protector]);
        var battle = (Permanent)await game.EnterAsync(you, new Battle("Fixture Siege", "", 20, subtypes: [CardSubtype.Siege]));
        Assert.Equal(protector.Id, battle.BattleProtectorId);
        return battle;
    }

    internal static async Task Attack(TestGame game, Player you, Permanent[] attackers, int happens, Func<Action<int>> watch,
        object? defender = null)
    {
        var foe = defender ?? game.Players.Last(seat => seat != you);
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, foe))]));
        Action<int>? happened = null;
        var looked = false;
        PriorityAction CheckAfterResolution(Majik.Core.Game.GameContext _)
        {
            if (game.Services.Stack.Count == 0)
            {
                happened!(happens);
                looked = true;
            }
            else
                game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, CheckAfterResolution);
            return PriorityAction.Pass;
        }

        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            happened = watch();
            game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, CheckAfterResolution);
            return PriorityAction.Pass;
        });

        game.Script(you).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
        {
            // An empty damage-step stack need not return priority to the same seat a second time.
            if (!looked && happened is not null)
            {
                happened(happens);
                looked = true;
            }
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(looked, "priority comes back once the abilities have resolved");
    }
}
