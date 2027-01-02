using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots do in one turn, at two and at four seats, with a spell whose kicker changes what it says: they pay
/// where the kicked words do more on that board, aim at what the announced form can really hit, and keep a spell that would do
/// nothing (CR 601.2b-c, 608.2c).</summary>
[OwnCardRows("whether both bots pay the kicker on that board, and what they aim at")]
public sealed class KickedSpellBotPlayTests
{
    private const string Held = "";

    // Lands, the bot's permanents, the first opponent's, and the first target the bot is expected to name ("" when it waits).
    [Theory]
    [InlineData("Overload", "3 Mountain", "Mind Stone", "Gilded Lotus", true, "Gilded Lotus")]
    [InlineData("Overload", "3 Mountain", "", "Wurmcoil Engine;Gilded Lotus;Mind Stone", true, "Gilded Lotus")]
    [InlineData("Overload", "3 Mountain", "", "Mind Stone", false, "Mind Stone")]
    [InlineData("Overload", "1 Mountain", "Mind Stone", "Gilded Lotus", false, Held)]
    [InlineData("Overload", "3 Mountain", "Mind Stone", "Wurmcoil Engine", false, Held)]
    [InlineData("Marsh Casualties", "5 Swamp", "Hill Giant", "Grizzly Bears;Grizzly Bears;Grizzly Bears", true, "Bob")]
    [InlineData("Marsh Casualties", "5 Swamp", "", "Llanowar Elves;Llanowar Elves", false, "Bob")]
    [InlineData("Marsh Casualties", "2 Swamp", "Llanowar Elves", "Llanowar Elves;Craw Wurm", false, "Bob")]
    [InlineData("Marsh Casualties", "5 Swamp", "Grizzly Bears;Grizzly Bears", "", false, Held)]
    [InlineData("Marsh Casualties", "5 Swamp", "Grizzly Bears", "Craw Wurm", false, Held)]
    [InlineData("Galadriel's Dismissal", "4 Plains", "Craw Wurm", "Hill Giant;Air Elemental", true, "Bob")]
    [InlineData("Galadriel's Dismissal", "4 Plains", "", "Craw Wurm;Hill Giant", false, Held)]
    public async Task InTheirOwnTurn(string name, string lands, string mine, string theirs, bool kicked, string target)
    {
        foreach (var (seats, shipped) in Tables)
        {
            using var game = Seat(seats, shipped);
            Place(game, game.Alice, lands, mine);
            Place(game, game.Bob, null, theirs);
            Expect(await Play(game, name, game.Alice), kicked, target);
        }
    }

    // The same in an opponent's turn, whose one card in hand the bot answers.
    [Theory]
    [InlineData("Prohibit", "4 Island", "", "Hill Giant", "4 Mountain", true, "Hill Giant")]
    [InlineData("Prohibit", "4 Island", "", "Craw Wurm", "6 Forest", false, Held)]
    [InlineData("Prohibit", "2 Island", "", "Hill Giant", "4 Mountain", false, Held)]
    [InlineData("Divine Resilience", "4 Plains", "Craw Wurm;Hill Giant;Serra Angel", "Wrath of God", "4 Plains", true, "Craw Wurm")]
    [InlineData("Divine Resilience", "4 Plains", "Craw Wurm", "Wrath of God", "4 Plains", false, "Craw Wurm")]
    [InlineData("Divine Resilience", "4 Plains", "Craw Wurm;Hill Giant", "Murder", "3 Swamp", false, "Craw Wurm")]
    [InlineData("Galadriel's Dismissal", "4 Plains", "Craw Wurm;Hill Giant;Serra Angel", "Wrath of God", "4 Plains", true, "Alice")]
    [InlineData("Galadriel's Dismissal", "4 Plains", "Craw Wurm;Hill Giant", "Murder", "3 Swamp", false, "Craw Wurm")]
    public async Task InAnswerToAnOpponent(string name, string lands, string mine, string threat, string theirLands, bool kicked, string target)
    {
        foreach (var (seats, shipped) in Tables)
        {
            using var game = Seat(seats, shipped);
            Place(game, game.Alice, lands, mine);
            Place(game, game.Bob, theirLands, "");
            game.Place(game.Bob, threat, ZoneType.Hand);
            Expect(await Play(game, name, game.Bob), kicked, target);
        }
    }

    [Theory]
    [InlineData("5 Swamp", "Craw Wurm;Grizzly Bears", true, "Craw Wurm")]
    [InlineData("5 Swamp", "Grizzly Bears", false, "Grizzly Bears")]
    [InlineData("1 Swamp", "Craw Wurm;Grizzly Bears", false, "Craw Wurm")]
    public async Task ACardBackOnTheBattlefieldIsWorthItsMana(string lands, string graveyard, bool kicked, string target)
    {
        foreach (var (seats, shipped) in Tables)
        {
            using var game = Seat(seats, shipped);
            Place(game, game.Alice, lands, "");
            foreach (var card in graveyard.Split(';')) game.Place(game.Alice, card, ZoneType.Graveyard);
            Expect(await Play(game, "Zuko's Conviction", game.Alice), kicked, target);
        }
    }

    // Half of each library against eight cards (CR 107.4, 701.17a).
    [Theory]
    [InlineData(6, 60, true, 30)]
    [InlineData(6, 18, false, 10)]
    [InlineData(2, 60, false, 52)]
    public async Task HalfALibraryIsPaidForWhereItIsManyCards(int lands, int library, bool kicked, int left)
    {
        foreach (var (seats, shipped) in Tables)
        {
            using var game = Seat(seats, shipped, library);
            Place(game, game.Alice, $"{lands} Island", "");
            var cast = Assert.Single(await Play(game, "Maddening Cacophony", game.Alice));
            Assert.Equal(kicked, cast.WasKicked);
            Assert.Equal(left, game.Bob.Zones.Library.Count);
        }
    }

    private static readonly (int Seats, bool Shipped)[] Tables = [(2, false), (2, true), (4, false), (4, true)];

    private static TestGame Seat(int seats, bool shipped, int library = 18)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", library)]);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, seed: 71, dave: seats == 4 ? seat : null);
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent());
        return game;
    }

    private static void Place(TestGame game, Player player, string? lands, string permanents)
    {
        if (lands?.Split(' ', 2) is [var count, var land])
            for (var i = int.Parse(count, System.Globalization.CultureInfo.InvariantCulture); i > 0; i--) game.Place(player, land);
        foreach (var name in permanents.Split(';', StringSplitOptions.RemoveEmptyEntries)) game.Place(player, name);
    }

    private static async Task<List<StackSpell>> Play(TestGame game, string name, Player active)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.SetTurn(active, turn: 2);
        await game.PlayOnAsync(active, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);
        return [.. casts.Where(cast => cast.Spell.Card == spell).Select(cast => Assert.IsType<StackSpell>(cast.Spell))];
    }

    private static void Expect(List<StackSpell> casts, bool kicked, string target)
    {
        if (target == Held)
        {
            Assert.Empty(casts);
            return;
        }
        var cast = Assert.Single(casts);
        Assert.Equal(kicked, cast.WasKicked);
        var aimed = cast.ChosenTargets.SelectMany(slot => slot as IEnumerable<object> ?? [slot]).First();
        Assert.Equal(target, aimed switch { Player player => player.Name, StackSpell spell => spell.Card.Name, ICard card => card.Name, _ => null });
    }
}
