using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// A printed "enters with counters" line is put on once, by the replacement
/// (CR 122.1, 122.6, 614.1c): no trigger adds the counters again once the
/// permanent has entered (CR 603.6a). Triskelion and Gemstone Mine had both;
/// Walking Ballista and Assaultron Invader are the controls.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("how many counters each route onto the battlefield leaves, with copies and counter doubling")]
public sealed class EntryCountersOnceInAGameTests
{
    private static TestGame Seats(int seats) => new(
        bob: new(), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static int PlusOne(ICard card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    private static List<int> Announced(TestGame game, ICard card)
    {
        var amounts = new List<int>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(e =>
        {
            if (ReferenceEquals(e.Target, card)) amounts.Add(e.Amount);
        });
        return amounts;
    }

    public static TheoryData<string, string, int, int> Casts()
    {
        var data = new TheoryData<string, string, int, int>();
        foreach (var seats in new[] { 2, 3, 4 })
        {
            data.Add("Triskelion", "CCCCCC", 3, seats);
            data.Add("Walking Ballista", "CCCC", 2, seats);
            data.Add("Assaultron Invader", "CCCC", 2, seats);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Casts))]
    public async Task ACreatureCast_HasItsCountersOnce_AfterPriority(string name, string mana, int counters, int seats)
    {
        using var game = Seats(seats);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var announced = Announced(game, card);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueX(2);

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        PlusOne(card).Should().Be(counters);
        announced.Should().Equal(counters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ALandPlayed_HasItsMiningCountersOnce(int seats)
    {
        using var game = Seats(seats);
        var land = game.Place(game.Alice, "Gemstone Mine", ZoneType.Hand);
        var announced = Announced(game, land);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        await game.ResolveAsync();

        ((Permanent)land).Counters.Count(CounterType.Mining).Should().Be(3);
        announced.Should().Equal(3);
    }

    [Theory]
    [InlineData("Triskelion", 2)]
    [InlineData("Triskelion", 4)]
    [InlineData("Gemstone Mine", 2)]
    [InlineData("Gemstone Mine", 4)]
    public async Task AnEntryThatIsNotACast_AndAReturn_PutThemOnceEach(string name, int seats)
    {
        using var game = Seats(seats);
        var kind = name == "Triskelion" ? CounterType.PlusOnePlusOne : CounterType.Mining;
        var card = (Card)game.Game.CreateCard(game.Alice, name);
        var announced = Announced(game, card);

        await game.EnterAsync(game.Alice, card);
        await game.ResolveAsync();
        ((Permanent)card).Counters.Count(kind).Should().Be(3);

        game.Leave(card, ZoneType.Hand);
        await game.EnterAsync(game.Alice, card);
        await game.ResolveAsync();

        ((Permanent)card).Counters.Count(kind).Should().Be(3);
        announced.Should().Equal(3, 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ABlinkedTriskelion_HasThreeAgain(int seats)
    {
        using var game = Seats(seats);
        var trike = game.Enter(game.Alice, "Triskelion");
        await game.ResolveAsync();
        var shift = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        var announced = Announced(game, trike);
        game.AddMana(game.Alice, "W");

        (await game.CastAsync(game.Alice, shift, trike)).Should().BeTrue();
        await game.ResolveAsync();

        PlusOne(trike).Should().Be(3);
        announced.Should().Equal(3);
    }

    [Theory]
    [InlineData("Clone", "Triskelion")]
    [InlineData("Vesuva", "Gemstone Mine")]
    public async Task APermanentThatEntersAsACopy_HasThemOnce(string copier, string original)
    {
        // The copy has the original's "enters with" line as it enters (CR 707.5).
        using var game = Seats(3);
        var kind = original == "Triskelion" ? CounterType.PlusOnePlusOne : CounterType.Mining;
        var copied = game.Enter(game.Alice, original);
        await game.ResolveAsync();
        var copy = (Card)game.Game.CreateCard(game.Bob, copier);
        var announced = Announced(game, copy);
        game.Script(game.Bob).QueueFromPile(copied);
        game.Script(game.Bob).QueueYesNo(true);

        await game.EnterAsync(game.Bob, copy);
        await game.ResolveAsync();

        ((Permanent)copy).Counters.Count(kind).Should().Be(3);
        announced.Should().Equal(3);
    }

    [Fact]
    public async Task ATokenCopyOfTriskelion_HasThemOnce()
    {
        using var game = Seats(2);
        var trike = game.Enter(game.Alice, "Triskelion");
        await game.ResolveAsync();
        var counterpart = game.Place(game.Alice, "Cackling Counterpart", ZoneType.Hand);
        game.AddMana(game.Alice, "1UU");

        (await game.CastAsync(game.Alice, counterpart, trike)).Should().BeTrue();
        await game.ResolveAsync();

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        PlusOne(token).Should().Be(3);
        PlusOne(trike).Should().Be(3);
    }

    [Theory]
    [InlineData("Doubling Season", 6, 2)]
    [InlineData("Doubling Season", 6, 4)]
    [InlineData("Hardened Scales", 4, 2)]
    [InlineData("Hardened Scales", 4, 3)]
    public async Task ACounterReplacement_AppliesToTheOnePlacement(string replacement, int counters, int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, replacement);
        var trike = (Card)game.Game.CreateCard(game.Alice, "Triskelion");
        var announced = Announced(game, trike);

        await game.EnterAsync(game.Alice, trike);
        await game.ResolveAsync();

        PlusOne(trike).Should().Be(counters);
        announced.Should().Equal(counters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnEntryWatcher_SeesAFourFourTriskelion_Once(int seats)
    {
        using var game = Seats(seats);
        var wrangler = game.Place(game.Alice, "Kronch Wrangler"); // power 4 or greater enters
        var trike = (Permanent)game.Enter(game.Alice, "Triskelion");

        await game.ResolveAsync();

        PlusOne(wrangler).Should().Be(1);
        PlusOne(trike).Should().Be(3);
    }
}
