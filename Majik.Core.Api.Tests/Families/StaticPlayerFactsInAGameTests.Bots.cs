using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticPlayerFactsInAGameTests
{
    [Fact]
    public void TheCombatBoardCapturesHandSizeWithoutTheCardsInIt()
    {
        using var game = Table(4);
        var underling = Build(game, "Akki Underling");
        var held = Enumerable.Range(0, 7).Select(_ => game.Place(game.Alice, "Forest", ZoneType.Hand)).ToArray();
        using var scope = game.Game.EnterScope();
        var ready = LegacyBoard.CaptureForCombat(game.Game);
        ready.Board.Find(game.Alice.Ref)!.HandSize.Should().Be(7);
        ready.Board.Find(held[0].Ref).Should().BeNull();
        ready.Compute()[underling.Ref].Power.Should().Be(4);

        game.Services.Zones.MoveCard(held[0], ZoneType.Hand, ZoneType.Graveyard, game.Alice);
        var spent = LegacyBoard.CaptureForCombat(game.Game);
        spent.Board.Find(game.Alice.Ref)!.HandSize.Should().Be(6);
        spent.Compute()[underling.Ref].Power.Should().Be(2);
        ready.Compute()[underling.Ref].Power.Should().Be(4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void SourcesSharingAPlayerAndQuestionShareOneAnswerPerBoardChange(int sources)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var recipients = new List<Permanent>();
        for (var n = 0; n < sources; n++)
        {
            var recipient = game.Place(game.Bob, new Creature("Aura Host Fixture", "", 3, 4));
            var aura = Build(game, "Taste for Mayhem", ZoneType.Hand);
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
                auraEntry: AuraEntry.AttachedTo(recipient));
            recipients.Add(recipient);
        }
        var effects = game.Services.Effects;
        var before = effects.PlayerGuardEvaluations;
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        foreach (var card in recipients) card.GetEffectivePower().Should().Be(5);
        (effects.PlayerGuardEvaluations - before).Should().Be(sources == 0 ? 0 : 1);

        AllocationMeasurement.MeasureBytes(() =>
        {
            foreach (var card in recipients) _ = card.GetEffectivePower();
        }).AtMost(0);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsUseThePublicThresholdWithEitherHiddenHand(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var underling = Build(game, "Akki Underling");
        underling.ClearSummoningSickness();
        foreach (var opponent in game.Players.Skip(1))
            game.Place(opponent, new Creature("Blocker Fixture", "", 3, 3));
        var concealed = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var swap = game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        var request = new AttackRequest(game.Alice, [underling], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        (await Ask()).Attackers.Should().BeEmpty();
        foreach (var _ in Enumerable.Range(0, 7)) game.Place(game.Alice, "Forest", ZoneType.Hand);
        var plan = await Ask();
        plan.Attackers.Should().ContainSingle(attack => attack.Attacker == underling);
        request.Check(plan).Should().BeNull();

        game.Services.Zones.MoveCard(concealed, ZoneType.Hand, ZoneType.Library, game.Bob);
        game.Services.Zones.MoveCard(swap, ZoneType.Library, ZoneType.Hand, game.Bob);
        (await Ask()).Attackers.Should().Equal(plan.Attackers);

        Task<CombatPlan> Ask()
        {
            IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 7) : new HeuristicBotAgent();
            return bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
        }
    }

    [Theory]
    [InlineData(19, true)]
    [InlineData(43, false)]
    public async Task FourSeatCombatFinishesWithPlayerThresholdsInPlay(int seed, bool firstUsesClientBot)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: seed);
        var kite = Build(game, "Eyekite");
        var jester = Build(game, "Demon's Jester");
        Build(game, "Honor Troll");
        foreach (var player in game.Players)
        {
            var useClient = (player == game.Alice) == firstUsesClientBot;
            game.SetAgent(player, useClient
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            var library = player == game.Alice ? 10 : 6;
            for (var n = 0; n < library; n++) game.Place(player, "Forest", ZoneType.Library);
            if (player != game.Alice) game.Place(player, new Creature("Blocker Fixture", "", 0, 4));
        }

        var damage = game.Record<CombatDamageDealtEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);
        faults.Faults.Should().BeEmpty();
        game.Players.Should().ContainSingle(player => !player.HasLost);
        damage.Should().Contain(hit => hit.SourceCard == kite || hit.SourceCard == jester);
    }
}
