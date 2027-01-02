using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticGroupBotGameTests
{
    [Fact]
    public void MarrowGnawerValuesOnlyTheRatsRemainingAfterPayment()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, "Marrow-Gnawer");
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        var cost = ability.Costs.OfType<ISacrificeChoiceCost>().Single();
        game.Place(game.Carol, "Typhoid Rats");
        SacrificeGain.OfAbility(ability, cost, game.Alice, game.Players, [source]).Should().Be(0);

        var rat = (Permanent)game.Place(game.Alice, "Typhoid Rats");
        game.Place(game.Alice, "Typhoid Rats");
        SacrificeGain.OfAbility(ability, cost, game.Alice, game.Players, [rat]).Should().Be(4);
        SacrificeGain.OfAbility(ability, cost, game.Alice, game.Players, [source]).Should().Be(4);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnOpponentsHiddenCardsDoNotChangeTheGroupCombatPlan(int seats, bool clientBot)
    {
        using var game = seats == 4 ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var jetmir = (Permanent)game.Place(game.Alice, "Jetmir, Nexus of Revels");
        var sliver = (Permanent)game.Place(game.Alice, "Sinew Sliver");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        foreach (var attacker in new[] { jetmir, sliver, ally }) attacker.ClearSummoningSickness();
        game.Place(game.Bob, new Creature("Guard", "", 0, 3));
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();

        var hidden = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var exchange = game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        var request = new AttackRequest(game.Alice, [jetmir, sliver, ally], game.Players, game.Services.Effects,
            game.Services.AttackRestrictions);
        var plan = await Ask();
        request.Check(plan).Should().BeNull();
        plan.Attackers.Should().Contain(attack => attack.Attacker == jetmir);

        game.Services.Zones.MoveCard(hidden, ZoneType.Hand, ZoneType.Library, game.Bob);
        game.Services.Zones.MoveCard(exchange, ZoneType.Library, ZoneType.Hand, game.Bob);
        (await Ask()).Attackers.Should().Equal(plan.Attackers);
        jetmir.GetEffectivePower().Should().Be(6);
        ally.HasEffectiveKeyword("Vigilance").Should().BeTrue();

        Task<CombatPlan> Ask()
        {
            IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
            return bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
        }
    }

    [Theory]
    [InlineData(17, true)]
    [InlineData(43, false)]
    public async Task GroupBonusesStayLiveThroughASeededFourSeatBotGame(int seed, bool clientStarts)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: seed);
        var jetmir = (Permanent)game.Place(game.Alice, "Jetmir, Nexus of Revels");
        game.Place(game.Alice, "Sinew Sliver");
        game.Place(game.Alice, "Crowned Ceratok");
        foreach (var player in game.Players)
        {
            var owner = player == game.Alice;
            game.SetAgent(player, owner == clientStarts
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            for (var index = 0; index < (owner ? 12 : 6); index++)
                game.Place(player, "Forest", ZoneType.Library);
            if (!owner) game.Place(player, new Creature("Other guard", "", 0, 4));
        }

        var combat = game.Record<CombatDamageDealtEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);
        faults.Faults.Should().BeEmpty();
        game.Players.Should().ContainSingle(player => !player.HasLost);
        combat.Should().Contain(hit => hit.SourceCard == jetmir);
    }
}
