using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class PlaneswalkerBotGamesTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, 19)]
    [InlineData(false, 31)]
    [InlineData(true, 19)]
    [InlineData(true, 31)]
    public async Task TheBotsPlayAFourSeatGameWithBothPlaneswalkers(bool clientBot, int seed)
    {
        var seat = new TestSeat(Life: 4, Deck: Enumerable.Repeat("Island", 16).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        var grist = (Permanent)game.Place(game.Alice, GristLoyaltyInAGameTests.Grist, ZoneType.Hand);
        var karn = (Permanent)game.Place(game.Alice, KarnLoyaltyInAGameTests.Karn, ZoneType.Hand);
        game.AddMana(game.Alice, "5BG");
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, grist)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.CastAsync(game.Alice, karn)).Should().BeTrue();
        await game.ResolveAsync();
        game.Place(game.Alice, "Mind Stone");
        game.Place(game.Alice, "Sol Ring", ZoneType.Exile);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var flyer = (Permanent)game.Place(game.Alice, "Air Elemental");
        flyer.ClearSummoningSickness();

        foreach (var (player, index) in game.Players.Select((player, index) => (player, index)))
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed + index))
                : new HeuristicBotAgent());

        var activations = game.Record<AbilityActivatedEvent>();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 20).WaitAsync(HangGuard.Bound);
        result.Winner.Should().BeSameAs(game.Alice);
        var loyalty = activations.Select(row => row.Ability).OfType<ActivatedAbility>()
            .Where(ability => ReferenceEquals(ability.Source, grist) || ReferenceEquals(ability.Source, karn))
            .Select(ability => (Source: (Permanent)ability.Source!,
                Change: ((Permanent)ability.Source!).Abilities.OfType<LoyaltyAbility>()
                    .Single(option => option.Effects.SequenceEqual(ability.Effects)).LoyaltyChange))
            .ToList();
        if (clientBot)
            loyalty.Should().Contain(action => action.Source == grist).And.Contain(action => action.Source == karn);
        else
            loyalty.Should().BeEmpty("the engine bot uses the CR 602 ability hook and passes on loyalty abilities");
        output.WriteLine($"{seed}, {(clientBot ? "client" : "engine")}: "
            + string.Join(", ", loyalty.Select(action => $"{action.Source.Name} {action.Change}")));
    }

    [Theory]
    [InlineData(GristLoyaltyInAGameTests.Grist, 2)]
    [InlineData(GristLoyaltyInAGameTests.Grist, 4)]
    [InlineData(KarnLoyaltyInAGameTests.Karn, 2)]
    [InlineData(KarnLoyaltyInAGameTests.Karn, 4)]
    public async Task ARecordedMinusTwoReplaysItsChoicesAndState(string name, int seats)
    {
        var decisions = new List<BotDecisionRecord>();
        string recorded;
        using (DeterministicIdScope.Push(new DeterministicIdSource(4741)))
        {
            using var live = Position();
            var walker = live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == name);
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateLoyaltyAbility(
                walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(ability => ability.LoyaltyChange == -2), []));
            agent.QueueYesNo(true);
            agent.OtherTargets = request => [request.LegalCandidates.OfType<ICard>().Single(card => card.Name == "Hill Giant")];
            agent.QueueChoice(candidates => [candidates.Single()]);
            live.SetAgent(live.Alice, new RecordingPlayerAgent(agent, decision =>
            {
                decisions.Add(decision);
                return Task.CompletedTask;
            }));
            recorded = await Finish(live);
        }

        var reader = new ScriptedPlayerAgent(JsonSerializer.Deserialize<List<BotDecisionRecord>>(
            JsonSerializer.Serialize(decisions))!);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(4741));
        using var replay = Position();
        replay.SetAgent(replay.Alice, reader);
        (await Finish(replay)).Should().Be(recorded);
        reader.Consumed.Should().Be(decisions.Count);

        TestGame Position()
        {
            var seat = new TestSeat(Deck: ["Island", "Island"]);
            var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
            game.Place(game.Alice, name);
            if (name == GristLoyaltyInAGameTests.Grist)
            {
                game.Place(game.Alice, "Grizzly Bears");
                game.Place(game.Bob, "Hill Giant");
            }
            else game.Place(game.Alice, "Sol Ring", ZoneType.Sideboard);
            return game;
        }

        async Task<string> Finish(TestGame game)
        {
            var activations = game.Record<AbilityActivatedEvent>();
            await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
            activations.Select(activation => activation.Ability.Source).OfType<ICard>()
                .Should().ContainSingle(card => card.Name == name);
            if (name == GristLoyaltyInAGameTests.Grist)
                game.Bob.Zones.Graveyard.CardsView.Should().ContainSingle(card => card.Name == "Hill Giant");
            else game.Alice.Zones.Hand.CardsView.Should().ContainSingle(card => card.Name == "Sol Ring");
            return StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount,
                includeStackIdentity: true);
        }
    }
}
