using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players;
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

    /// <summary>CR 614.12, 704.5f: a 0/0 that can copy nothing better waits in the hand, for X too.</summary>
    [Theory]
    [InlineData("Clone", false)]
    [InlineData("Clone", true)]
    [InlineData("Phantasmal Image", false)]
    [InlineData("Phantasmal Image", true)]
    [InlineData("Altered Ego", false)]
    [InlineData("Altered Ego", true)]
    public async Task ACopyWaitsForSomethingToCopy(string name, bool client)
    {
        foreach (var (mine, theirs, copied) in new[]
            { (null, null, null), ("Isamaru, Hound of Konda", null, null), ("Llanowar Elves", "Serra Angel", "Serra Angel") })
        {
            using var game = Alone(client, "Island", "Forest");
            if (mine is not null) game.Place(game.Alice, mine);
            if (theirs is not null) game.Place(game.Bob, theirs);
            var copy = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

            await game.RunTurnAsync(game.Alice);

            copy.Zone.Should().Be(copied is null ? ZoneType.Hand : ZoneType.Battlefield);
            if (copied is not null) copy.GetEffectiveName().Should().Be(copied);
        }
    }

    /// <summary>CR 704.5f: on the bot's own turn too, a body that stays is better than a 0/0, and the tougher of two that can't
    /// attack is better still.</summary>
    [Theory]
    [InlineData(false, "Kobolds of Kher Keep")]
    [InlineData(true, "Kobolds of Kher Keep")]
    [InlineData(false, "Kobolds of Kher Keep", "Kraken Hatchling")]
    [InlineData(true, "Kobolds of Kher Keep", "Kraken Hatchling")]
    [InlineData(false, "Walking Ballista", "Kobolds of Kher Keep")]
    [InlineData(true, "Walking Ballista", "Kobolds of Kher Keep")]
    public async Task AnEnteringCloneCopiesAWeakBodyRatherThanDie(bool client, params string[] donors)
    {
        using var game = new TestGame();
        foreach (var donor in donors) PlaceDonor(game, donor);
        var clone = (Permanent)game.Place(game.Alice, "Clone", ZoneType.Hand);
        game.AddMana(game.Alice, "3U");
        (await game.CastAsync(game.Alice, clone)).Should().BeTrue();
        game.SetAgent(game.Alice, Bot(game.Alice, client));

        await game.ResolveAsync();

        clone.Zone.Should().Be(ZoneType.Battlefield);
        clone.GetEffectiveName().Should().Be(donors[^1]);
    }

    /// <summary>CR 707.2, 704.5f: counters aren't copied, so a donor that lives only by them is no reason to cast a Clone.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACloneWaitsWhenItsOnlyDonorLivesByItsCounters(bool client)
    {
        using var game = Alone(client, "Island");
        var donor = PlaceDonor(game, "Walking Ballista");
        var clone = game.Place(game.Alice, "Clone", ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        donor.Zone.Should().Be(ZoneType.Battlefield);
        clone.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>CR 508.1, 614.12: a raid copy is offered only after the attack.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARaidCopyIsCastAfterTheAttack(bool client)
    {
        using var game = Alone(client, "Island", "Mountain");
        ((Permanent)game.Place(game.Alice, "Serra Angel")).ClearSummoningSickness();
        var raider = (Permanent)game.Place(game.Alice, "Protean Raider", ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        raider.Zone.Should().Be(ZoneType.Battlefield);
        raider.GetEffectiveName().Should().Be("Serra Angel");
        game.Bob.LifeTotal.Should().Be(16);
    }

    private static IPlayerAgent Bot(Player player, bool client) =>
        client ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent();

    // A Ballista has no toughness of its own: two counters keep it alive.
    private static Permanent PlaceDonor(TestGame game, string name)
    {
        var donor = (Permanent)game.Game.CreateCard(game.Bob, name);
        if (name == "Walking Ballista") donor.Counters.Add(CounterType.PlusOnePlusOne, 2);
        game.Place(game.Bob, donor);
        return donor;
    }

    private static TestGame Alone(bool client, params string[] lands)
    {
        var seat = new TestSeat(Deck: ["Island"]);
        var game = new TestGame(seat, seat);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        for (var i = 0; i < 4; i++)
            foreach (var land in lands) game.Place(game.Alice, land);
        return game;
    }
}
