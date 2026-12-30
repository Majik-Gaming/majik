using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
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
    public async Task BothPlaneswalkersAreUsedInAFourSeatGame(bool clientBot, int seed)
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
        loyalty.Should().Contain(action => action.Source == grist).And.Contain(action => action.Source == karn);
        output.WriteLine($"{seed}, {(clientBot ? "client" : "engine")}: "
            + string.Join(", ", loyalty.Select(action => $"{action.Source.Name} {action.Change}")));
    }
}
