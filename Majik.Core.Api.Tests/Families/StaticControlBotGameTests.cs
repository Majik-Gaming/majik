using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticControlBotGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OnlyThePublicEnablerChangesWhetherTheNewCreatureCanAttack(int seats, bool client)
    {
        using var game = seats == 4 ? new TestGame(carol: new(), dave: new()) : new TestGame();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var attacker = (Permanent)game.Enter(game.Alice, "Jund Hackblade");
        var hidden = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var exchange = game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        using var scope = game.Game.EnterScope();

        (await Ask()).Attackers.Should().BeEmpty();
        game.Place(game.Alice, "Bant Sureblade");
        var enabled = await Ask();
        enabled.Attackers.Should().ContainSingle(declaration => declaration.Attacker == attacker);
        game.Services.Zones.MoveCard(hidden, ZoneType.Hand, ZoneType.Library, game.Bob);
        game.Services.Zones.MoveCard(exchange, ZoneType.Library, ZoneType.Hand, game.Bob);
        (await Ask()).Attackers.Should().Equal(enabled.Attackers);

        async Task<CombatPlan> Ask()
        {
            var request = new AttackRequest(game.Alice, BlockLegality.CanAttack(attacker, out _) ? [attacker] : [],
                game.Players, game.Services.Effects,
                game.Services.AttackRestrictions);
            IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Midrange", seed: 17) : new HeuristicBotAgent();
            var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
            request.Check(plan).Should().BeNull();
            return plan;
        }
    }

    [Theory]
    [InlineData(31, true)]
    [InlineData(73, false)]
    public async Task TheBonusesAreAvailableInASeededFourSeatBotGame(int seed, bool clientStarts)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: seed);
        var blade = game.Place(game.Alice, "Jund Hackblade");
        var scout = game.Place(game.Alice, "Kumena's Speaker");
        game.Place(game.Alice, "Bant Sureblade");
        game.Place(game.Alice, "Island");
        foreach (var player in game.Players)
        {
            var owner = player == game.Alice;
            game.SetAgent(player, owner == clientStarts
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            for (var index = 0; index < (owner ? 12 : 6); index++)
                game.Place(player, "Forest", ZoneType.Library);
        }

        var combat = game.Record<CombatDamageDealtEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);
        faults.Faults.Should().BeEmpty();
        game.Players.Should().ContainSingle(player => !player.HasLost);
        combat.Should().Contain(hit => hit.SourceCard == blade && hit.Amount == 3);
        combat.Should().Contain(hit => hit.SourceCard == scout && hit.Amount == 2);
    }
}
