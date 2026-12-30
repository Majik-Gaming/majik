using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 614.12, 704.5f: neither bot casts a creature whose own text leaves it no toughness as it enters, nor crews a
/// Vehicle that would die of it. The size asked for is the one on the battlefield, not the one in hand.</summary>
public sealed class BotEntrySizeTests
{
    public static TheoryData<string, int, string[], string[], bool> Entries => new()
    {
        { "Death's Shadow", 20, [], [], false },
        { "Death's Shadow", 13, [], [], false },
        { "Death's Shadow", 12, [], [], true },
        { "Death's Shadow", 13, ["Glorious Anthem"], [], true },
        { "Ancient Ooze", 20, [], [], false },
        { "Ancient Ooze", 20, ["Forest", "Memnite"], [], false }, // mana value 0 (CR 202.3)
        { "Ancient Ooze", 20, ["Grizzly Bears"], [], true },
        { "Boneyard Mycodrax", 20, [], [], false },
        { "Boneyard Mycodrax", 20, [], ["Shock"], false },
        { "Boneyard Mycodrax", 20, [], ["Hill Giant"], true },
        { "Plague Rats", 20, [], [], true }, // 0/0 in hand, 1/1 as it enters
        { "Grizzly Bears", 20, [], [], true },
        { "Mogg Squad", 20, ["Grizzly Bears", "Hill Giant", "Memnite"], [], false }, // 3/3, -1/-1 for each other creature
        { "Mogg Squad", 20, ["Grizzly Bears", "Hill Giant"], [], true },
    };

    [Theory]
    [MemberData(nameof(Entries))]
    public void ACreatureThatWouldDieAsItEntersIsNotCast(string name, int life, string[] held, string[] buried, bool worth)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            for (var i = 0; i < 7; i++)
                foreach (var land in new[] { "Swamp", "Mountain", "Forest", "Plains" }) game.Place(game.Alice, land);
            foreach (var card in held) game.Place(game.Alice, card);
            foreach (var card in buried) game.Place(game.Alice, card, ZoneType.Graveyard);
            game.Alice.SetLifeTotal(life);
            var asked = game.Place(game.Alice, name, ZoneType.Hand);
            game.SetTurn(game.Alice);
            var context = game.Context(game.Alice);

            Assert.Equal(worth, EntryReturnPolicy.WorthCasting(asked, game.Alice, context));
            Assert.Equal(worth, LegalActionEnumerator.ForPriority(context, game.Alice).OfType<PriorityAction.CastSpell>()
                .Any(cast => ReferenceEquals(cast.Card, asked)));
        }
    }

    // A hand counts without the card that leaves it: three others make Grim Strider 3/3.
    [Theory]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void AHandIsCountedWithoutTheCardItself(int others, bool worth)
    {
        using var game = Table(2);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Swamp");
        for (var i = 0; i < others; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        var strider = game.Place(game.Alice, "Grim Strider", ZoneType.Hand);
        game.SetTurn(game.Alice);
        Assert.Equal(worth, EntryReturnPolicy.WorthCasting(strider, game.Alice, game.Context(game.Alice)));
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(13, false)]
    [InlineData(12, true)]
    public void AVehicleThatWouldDieIsNotCrewed(int life, bool worth)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            var ride = (Permanent)game.Place(game.Alice, "The Last Ride");
            ride.ClearSummoningSickness();
            game.Place(game.Alice, "Hill Giant");
            game.Alice.SetLifeTotal(life);
            game.SetTurn(game.Alice);
            var crew = ride.Abilities.OfType<ActivatedAbility>().Single(ability =>
                ability.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCrewed });
            Assert.Equal(worth, LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
                .OfType<PriorityAction.ActivateAbility>().Any(offer => ReferenceEquals(offer.Ability, crew)));
        }
    }

    [Theory]
    [InlineData("heuristic", 2)]
    [InlineData("heuristic", 4)]
    [InlineData("mcts", 2)]
    [InlineData("mcts", 4)]
    [InlineData(null, 2)]
    [InlineData(null, 4)]
    public async Task ABotsTurnLosesNoneOfThem(string? strategy, int seats)
    {
        using var game = Table(seats);
        game.SetAgent(game.Alice, strategy is null ? new HeuristicBotAgent()
            : BotSeat.Create(game.Alice, "Burn", 1, strategy));
        for (var i = 0; i < 6; i++) { game.Place(game.Alice, "Swamp"); game.Place(game.Alice, "Forest"); }
        var ride = (Permanent)game.Place(game.Alice, "The Last Ride");
        ride.ClearSummoningSickness();
        ((Permanent)game.Place(game.Alice, "Ornithopter")).ClearSummoningSickness();
        ((Permanent)game.Place(game.Alice, "Darksteel Myr")).ClearSummoningSickness();
        var held = new[] { "Death's Shadow", "Boneyard Mycodrax" }.Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        var rats = game.Place(game.Alice, "Plague Rats", ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        Assert.All(held, card => Assert.Equal(ZoneType.Hand, card.Zone));
        Assert.Equal(ZoneType.Battlefield, ride.Zone);
        Assert.Equal(ZoneType.Battlefield, rats.Zone);
    }

    private static TestGame Table(int seats) => seats == 2
        ? new(alice: Library(), bob: Library(), playersGame: true)
        : new(alice: Library(), bob: Library(), carol: Library(), dave: Library(), playersGame: true);

    private static TestSeat Library() => new(Deck: [.. Enumerable.Repeat("Swamp", 10)]);
}
