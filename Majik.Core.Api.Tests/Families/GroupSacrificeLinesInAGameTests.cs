using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Each opponent sacrifices a [kind] of their choice" mode by mode of the printed cards, and "each player sacrifices
/// all permanents they control that are one or more colors" (CR 101.4, 701.21a).</summary>
public sealed class GroupSacrificeLinesInAGameTests
{
    private const string Edict = "Sheoldred's Edict";
    private const string Poison = "Pick Your Poison";

    // Card, mode, mana, what that mode takes, and what it must leave.
    public static TheoryData<string, int, string, string, string> Modes => new()
    {
        { Edict, 0, "1B", "Grizzly Bears", "token" },
        { Edict, 1, "1B", "token", "Grizzly Bears" },
        { Edict, 2, "1B", "Jace Beleren", "Grizzly Bears" },
        { Poison, 0, "G", "Mind Stone", "Grizzly Bears" },
        { Poison, 1, "G", "Glorious Anthem", "Mind Stone" },
        { Poison, 2, "G", "Storm Crow", "Grizzly Bears" },
    };

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EveryModeTakesOnlyItsOwnKindFromEveryOpponent(
        string card, int mode, string mana, string taken, string left)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var size = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            game.SetTurn(game.Alice);
            var theirs = game.Players.Where(player => player != game.Alice)
                .Select(player => (Taken: Put(game, player, taken), Left: Put(game, player, left))).ToArray();
            var mine = Put(game, game.Alice, taken);
            var sacrifices = game.Record<PermanentSacrificedEvent>();

            await Cast(game, card, mode, mana);

            sacrifices.Should().HaveCount(theirs.Length);
            foreach (var (gone, kept) in theirs)
            {
                sacrifices.Should().ContainSingle(e => e.SacrificedCard == gone
                    && e.SacrificingPlayer == gone.Owner && e.WasToken == (taken == "token"));
                gone.IsPresentOnBattlefield.Should().BeFalse($"{card} mode {mode} at {seats} seats takes {taken}");
                kept.IsPresentOnBattlefield.Should().BeTrue($"{card} mode {mode} at {seats} seats leaves {left}");
            }
            mine.IsPresentOnBattlefield.Should().BeTrue("\"each opponent\" is not the caster");
        }
    }

    // CR 102.2, 102.3: in a team game a teammate is no opponent.
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ATeammateKeepsTheirPermanent(string card, int mode, string mana, string taken, string left)
    {
        _ = left;
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        game.SetTurn(game.Alice);
        var teammates = Put(game, game.Carol, taken);
        var opponents = new[] { game.Bob, game.Players[3] }.Select(player => Put(game, player, taken)).ToArray();

        await Cast(game, card, mode, mana);

        teammates.IsPresentOnBattlefield.Should().BeTrue($"{card} mode {mode} names opponents only");
        opponents.Should().OnlyContain(permanent => !permanent.IsPresentOnBattlefield);
    }

    // CR 702.9: flying is read as the spell resolves, and a Vehicle that is not crewed is no creature.
    [Fact]
    public async Task ACreatureWithFlyingIsOneThatFliesNow()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var copter = Put(game, game.Bob, "Smuggler's Copter");
        var walker = Put(game, game.Bob, "Grizzly Bears");

        await Cast(game, Poison, 2, "G");

        copter.IsPresentOnBattlefield.Should().BeTrue();
        walker.IsPresentOnBattlefield.Should().BeTrue();
    }

    // CR 701.21a: indestructible and hexproof do not stop a sacrifice.
    [Fact]
    public async Task AnIndestructibleArtifactIsSacrificed()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var myr = Put(game, game.Bob, "Darksteel Myr");

        await Cast(game, Poison, 0, "G");

        myr.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 701.21a: the player who sacrifices chooses, and a sacrificed token is known as one (CR 111.7).
    [Fact]
    public async Task TheOpponentChoosesWhichCreatureToGiveUp()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var chosen = Put(game, game.Bob, "Hill Giant");
        var token = Put(game, game.Bob, "token");
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        game.Script(game.Bob).QueueChoice(offered => [chosen]);

        await Cast(game, Edict, 0, "1B");

        chosen.Zone.Should().Be(ZoneType.Graveyard);
        bears.IsPresentOnBattlefield.Should().BeTrue();
        token.IsPresentOnBattlefield.Should().BeTrue();
        sacrificed.Should().ContainSingle().Which.Should().Match<PermanentSacrificedEvent>(
            e => e.SacrificedCard == chosen && e.SacrificingPlayer == game.Bob && !e.WasToken);
    }

    // CR 101.4, 105.2, 701.21a: every permanent with a color, the caster's too; colorless ones and uncolored lands stay.
    [Fact]
    public async Task AllIsDustTakesEveryColoredPermanentOfEveryPlayer()
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var size = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            game.SetTurn(game.Alice);
            var colored = game.Players.SelectMany(player => new[] { "Grizzly Bears", "Glorious Anthem", "token" }
                .Select(name => Put(game, player, name))).ToArray();
            var colorless = game.Players.SelectMany(player => new[] { "Memnite", "Mind Stone", "Plains" }
                .Select(name => Put(game, player, name))).ToArray();
            var sacrificed = game.Record<PermanentSacrificedEvent>();

            await CastAllIsDust(game);

            colored.Should().OnlyContain(permanent => !permanent.IsPresentOnBattlefield);
            colorless.Should().OnlyContain(permanent => permanent.IsPresentOnBattlefield);
            sacrificed.Should().HaveCount(colored.Length);
            sacrificed.Count(e => e.WasToken).Should().Be(seats);
        }
    }

    // CR 603.10a: the permanents leave at once, so each one that watches for a death sees the others die.
    [Fact]
    public async Task AllIsDustsCreaturesDieTogether()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Put(game, game.Alice, "Blood Artist");
        game.Script(game.Alice).OtherTargets = _ => [game.Bob];
        Put(game, game.Bob, "Grizzly Bears");

        await CastAllIsDust(game);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22, "Blood Artist sees its own death and the other");
    }

    private static async Task CastAllIsDust(TestGame game)
    {
        var card = game.Place(game.Alice, "All Is Dust", ZoneType.Hand);
        game.AddMana(game.Alice, "7");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task Cast(TestGame game, string name, int mode, string mana)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueMode(mode);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static Permanent Put(TestGame game, Player owner, string what)
    {
        if (what == "token")
        {
            var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Exile);
            using (game.Game.EnterScope())
                return TokenFactory.CreateCopies(bears, owner, 1, game.Services.Zones).Single();
        }

        // A planeswalker needs its loyalty, which it gets as it enters (CR 306.5b).
        return what == "Jace Beleren"
            ? (Permanent)game.Enter(owner, what)
            : (Permanent)game.Place(owner, what);
    }
}
