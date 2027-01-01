using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project item 352985343: bots play whole turns with cards that enter as a copy (CR 614.12, 707.5), at two and four
/// seats. Each copy question a bot meets is answered and the game runs on.</summary>
public sealed class BotEntryCopyGamesTests
{
    private static readonly string[] Deck =
    [
        .. Enumerable.Repeat("Island", 9), .. Enumerable.Repeat("Swamp", 8), .. Enumerable.Repeat("Vesuva", 3),
        .. Enumerable.Repeat("Voq, Torchbearer", 4), .. Enumerable.Repeat("Quicksilver Gargantuan", 2),
        .. Enumerable.Repeat("Sculpting Steel", 3), .. Enumerable.Repeat("Mirrormade", 3), .. Enumerable.Repeat("Clone", 2),
        .. Enumerable.Repeat("Typhoid Rats", 4), .. Enumerable.Repeat("Ornithopter", 4), .. Enumerable.Repeat("Coral Merfolk", 4),
    ];

    [Theory]
    [InlineData(2, 7)]
    [InlineData(4, 7)]
    [InlineData(4, 19)]
    public async Task BotsPlayTheCards(int seats, int seed)
    {
        var seat = new TestSeat(Deck: Deck);
        using var game = new TestGame(alice: seat, bob: seat, carol: seats > 2 ? seat : null, dave: seats > 3 ? seat : null, seed: seed);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", 1));
        var copies = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(moved =>
        {
            if (moved.ToZone != ZoneType.Battlefield || moved.Card is not Permanent entered) return;
            if (CopyGifts.Latest(game.Services.Effects, entered) is not null) copies.Add(game.Services.Effects.Compute(entered).Name);
        });

        var result = await game.PlayFromStartAsync(turns: 8 * seats);

        result.Should().NotBeNull();
        copies.Should().NotBeEmpty();
        if (seed == 7) copies.Should().Contain(["Ornithopter", "Island"], "an artifact and a land were copied");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ANonlegendaryCopyIsWorthMaking(int seats, bool client)
    {
        var seat = new TestSeat(Deck: ["Island"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var you = game.Alice;
        game.SetAgent(you, client ? new BotPlayerAgent(you, new BotConfig("Default")) : new HeuristicBotAgent());
        for (var land = 0; land < 4; land++) game.Place(you, "Island");
        var original = game.Place(you, "Isamaru, Hound of Konda");
        game.Place(you, "Llanowar Elves");
        game.Place(game.Bob, "Hill Giant");
        var copy = (Permanent)game.Place(you, "Spark Double", ZoneType.Hand);

        await game.RunTurnAsync(you);

        copy.Zone.Should().Be(ZoneType.Battlefield);
        copy.GetEffectiveName().Should().Be(original.Name);
        copy.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        original.Zone.Should().Be(ZoneType.Battlefield);
    }
}
