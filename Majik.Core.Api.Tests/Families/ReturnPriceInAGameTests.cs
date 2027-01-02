using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Exercises the printed return prices and the players named by each instruction.")]
public sealed class ReturnPriceInAGameTests
{
    [Theory]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, false, false)]
    public async Task KarooRequiresAnUntappedPlainsAndAllowsDeclining(int seats, bool tapped, bool pay)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var you = game.Alice;
        var plains = (Permanent)game.Place(you, "Plains");
        game.Place(you, "Island");
        if (tapped) Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(plains, Assert.Single(plains.Abilities.OfType<IManaAbility>()))));
        var karoo = (Permanent)game.Place(you, "Karoo", ZoneType.Hand);
        game.Script(you).QueueYesNo(pay);

        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(karoo)));
        await game.ResolveAsync();

        var paid = !tapped && pay;
        Assert.Equal(paid ? ZoneType.Battlefield : ZoneType.Graveyard, karoo.Zone);
        Assert.Equal(paid ? ZoneType.Hand : ZoneType.Battlefield, plains.Zone);
    }

    public static IEnumerable<object[]> Lands()
    {
        foreach (var seats in new[] { 2, 4 })
        {
            yield return [seats, "Coral Atoll", "Island", "{C}{U}", true];
            yield return [seats, "Dormant Volcano", "Mountain", "{C}{R}", true];
            yield return [seats, "Everglades", "Swamp", "{C}{B}", true];
            yield return [seats, "Jungle Basin", "Forest", "{C}{G}", true];
            yield return [seats, "Karoo", "Plains", "{C}{W}", true];
            yield return [seats, "Crosis's Catacombs", "Island", "{U}{B}{R}", false];
            yield return [seats, "Darigaaz's Caldera", "Swamp", "{B}{R}{G}", false];
            yield return [seats, "Dromar's Cavern", "Plains", "{W}{U}{B}", false];
            yield return [seats, "Rith's Grove", "Mountain", "{R}{G}{W}", false];
            yield return [seats, "Treva's Ruins", "Forest", "{G}{W}{U}", false];
        }
    }

    [Theory]
    [MemberData(nameof(Lands))]
    public async Task TheLandReturnsThePrintedKindAndHasItsPrintedMana(
        int seats, string name, string land, string mana, bool entersTapped)
    {
        using var game = AtSeats(seats);
        var you = game.Alice;
        var eligible = (Permanent)game.Place(you, land);
        if (!entersTapped)
            Assert.True(await game.ActAsync(you,
                new PriorityAction.ActivateManaAbility(eligible, Assert.Single(eligible.Abilities.OfType<IManaAbility>()))));
        game.Place(you, "Grizzly Bears");
        var entered = (Permanent)game.Place(you, name, ZoneType.Hand);
        game.Script(you).QueueYesNo(true);

        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(entered)));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, eligible.Zone);
        Assert.Equal(ZoneType.Battlefield, entered.Zone);
        Assert.Equal(entersTapped, entered.IsTapped);
        var abilities = entered.Abilities.OfType<IManaAbility>().ToArray();
        if (entersTapped) Assert.Equal(ManaCost.Parse(mana), Assert.Single(abilities).ManaGenerated);
        else
        {
            Assert.Equal(3, abilities.Length);
            Assert.All(mana.Where(char.IsLetter), symbol =>
                Assert.Contains(abilities, ability => ability.ManaGenerated == ManaCost.Parse($"{{{symbol}}}")));
        }
    }

    public static IEnumerable<object[]> Entries()
    {
        foreach (var seats in new[] { 2, 4 })
        {
            yield return [seats, "Bull Elephant", "CCCG", "Forest", 2, false];
            yield return [seats, "Faerie Impostor", "U", "Grizzly Bears", 1, false];
            yield return [seats, "Quickling", "CU", "Grizzly Bears", 1, false];
            yield return [seats, "Glint Hawk", "W", "Mind Stone", 1, false];
            yield return [seats, "Drake Familiar", "CU", "Glorious Anthem", 1, true];
        }
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task EntryPaysWithTheCompleteLivePrice(int seats, string name, string mana,
        string fodder, int count, bool opposing)
    {
        using var game = AtSeats(seats);
        var payer = game.Alice;
        var owner = opposing ? game.Bob : payer;
        var returned = Enumerable.Range(0, count).Select(_ => game.Place(owner, fodder)).ToArray();
        var source = game.Place(payer, name, ZoneType.Hand);
        game.AddMana(payer, mana);
        game.Script(payer).QueueYesNo(true);

        Assert.True(await game.CastAsync(payer, source));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.All(returned, card => Assert.Contains(card, owner.Zones.Hand.GetCards()));
    }

    [Theory]
    [InlineData(2, "Living Tsunami", "Forest")]
    [InlineData(4, "Living Tsunami", "Forest")]
    [InlineData(2, "Waterspout Djinn", "Island")]
    [InlineData(4, "Waterspout Djinn", "Island")]
    public async Task TwoUpkeepPaymentsCannotUseTheSameLand(int seats, string name, string land)
    {
        using var game = AtSeats(seats);
        var player = game.Alice;
        var first = game.Place(player, name);
        var second = game.Place(player, name);
        var returned = game.Place(player, land);
        game.Script(player).QueueYesNo(true);
        game.SetTurn(player);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Hand, returned.Zone);
        Assert.Contains(ZoneType.Graveyard, new[] { first.Zone, second.Zone });
        Assert.Contains(ZoneType.Battlefield, new[] { first.Zone, second.Zone });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CurfewGathersEveryPlayersChoiceBeforeMovingToOwners(int seats)
    {
        using var game = AtSeats(seats);
        var alice = game.Alice;
        var bob = game.Bob;
        var creatures = game.Players.Select(p => (Permanent)game.Place(p, "Grizzly Bears")).ToArray();
        using (game.Game.EnterScope())
        {
            creatures[0].ChangeController(bob);
            creatures[1].ChangeController(alice);
        }
        var chosen = new[] { creatures[1], creatures[0] }.Concat(creatures.Skip(2)).ToArray();
        var order = new List<Permanent>();
        for (var seat = 0; seat < seats; seat++)
        {
            var player = game.Players[seat];
            game.Place(player, "Hill Giant");
            var creature = chosen[seat];
            game.Script(player).QueueChoice(options =>
            {
                Assert.All(creatures, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
                order.Add(creature);
                return [Assert.Single(options, option => ReferenceEquals(option, creature))];
            });
        }
        var curfew = game.Place(alice, "Curfew", ZoneType.Hand);
        game.AddMana(alice, "U");

        Assert.True(await game.CastAsync(alice, curfew));
        await game.ResolveAsync();

        Assert.Equal(chosen, order);
        Assert.All(creatures, card => Assert.Contains(card, card.Owner!.Zones.Hand.GetCards()));
    }

    [Theory]
    [InlineData(2, "Sunken Hope")]
    [InlineData(4, "Sunken Hope")]
    [InlineData(2, "Blood Clock")]
    [InlineData(4, "Blood Clock")]
    public async Task TheUpkeepPlayerMakesTheChoice(int seats, string name)
    {
        using var game = AtSeats(seats);
        game.Place(game.Alice, name);
        var returned = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");
        game.Script(game.Bob).QueueYesNo(false);
        game.Script(game.Bob).QueueChoice(options => [Assert.Single(options, option => ReferenceEquals(option, returned))]);
        game.SetTurn(game.Bob);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Contains(returned, game.Bob.Zones.Hand.GetCards());
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ManaBreachAsksTheCaster(int seats)
    {
        using var game = AtSeats(seats);
        game.Place(game.Alice, "Mana Breach");
        var bob = game.Bob;
        var land = game.Place(bob, "Forest");
        game.Place(game.Alice, "Island");
        game.SetTurn(bob);
        game.AddMana(bob, "CG");
        var bears = game.Place(bob, "Grizzly Bears", ZoneType.Hand);

        Assert.True(await game.CastAsync(bob, bears));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Contains(land, bob.Zones.Hand.GetCards());
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
    }

    private static TestGame AtSeats(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
}
