using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RoleAndIncubateInstructionInAGameTests
{
    private static Permanent[] Tokens(TestGame game, string name) => game.Alice.Zones.Battlefield.GetCards()
        .OfType<Permanent>().Where(card => card.IsToken && card.Name == name).ToArray();

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RoleForEachCreatureStillLegal(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        Table.Count();
        var survives = game.Place(game.Alice, "Grizzly Bears");
        var leaves = game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Become Brutes", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{1}{R}");
        game.Script(game.Alice).QueueTargets([survives, leaves]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        game.Leave(leaves, ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Same(survives, Assert.Single(Tokens(game, "Monster")).AttachedTo);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Become Brutes")]
    [InlineData("Cut In")]
    [InlineData("Eriette's Whisper")]
    [InlineData("Glistening Dawn")]
    [InlineData("Merciless Repurposing")]
    [InlineData("Monstrous Rage")]
    [InlineData("Return Triumphant")]
    [InlineData("Royal Treatment")]
    [InlineData("Shatter the Oath")]
    [InlineData("Twisted Fealty")]
    [InlineData("Witch's Mark")]
    [Validates("Become Brutes", 1)]
    [Validates("Cut In", 1), Validates("Cut In", 2)]
    [Validates("Eriette's Whisper", 1)]
    [Validates("Merciless Repurposing", 1)]
    [Validates("Monstrous Rage", 1)]
    [Validates("Return Triumphant", 1)]
    [Validates("Royal Treatment", 1)]
    [Validates("Shatter the Oath", 1)]
    [Validates("Twisted Fealty", 1), Validates("Twisted Fealty", 2)]
    [Validates("Witch's Mark", 1), Validates("Witch's Mark", 2)]
    [Validates("Glistening Dawn", 1)]
    public async Task SpellsFollowAllTheirInstructions(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            await PlaySpell(name, seats);
            if (name is "Twisted Fealty" or "Witch's Mark") await PlaySpell(name, seats, decline: true);
        }
    }

    // CR 700.2a, 111.10q: each choice of the entering creature, and the drain when the Wicked Role leaves the battlefield.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Charming Scoundrel")]
    public async Task EachChoiceOfTheEnteringCreature(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var choice in new[] { 0, 1, 2 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(playersGame: true);
            Table.Count();
            game.SetTurn(game.Alice);
            var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
            var held = game.Place(game.Alice, "Memnite", ZoneType.Hand);
            var next = game.Place(game.Alice, "Forest", ZoneType.Library);
            var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            game.Script(game.Alice).QueueMode(choice);
            if (choice == 0) game.Script(game.Alice).QueueFromHand(held);
            if (choice == 2) game.Script(game.Alice).QueueTargets([host]);
            game.AddMana(game.Alice, "{1}{R}");

            Assert.True(await game.CastAsync(game.Alice, source));
            await game.ResolveAsync();

            Assert.Equal(ZoneType.Battlefield, source.Zone);
            Assert.True(source.HasEffectiveKeyword("Haste"));
            Assert.Equal(choice == 0 ? ZoneType.Graveyard : ZoneType.Hand, held.Zone);
            Assert.Equal(choice == 0 ? ZoneType.Hand : ZoneType.Library, next.Zone);
            Assert.Equal(choice == 1 ? 1 : 0, Tokens(game, "Treasure Token").Length);
            Assert.Equal(choice == 2 ? 1 : 0, Tokens(game, "Wicked").Length);
            Assert.Equal(choice == 2 ? (3, 3) : (2, 2), (host.GetEffectivePower(), host.GetEffectiveToughness()));
            Assert.Equal((3, 3), (theirs.GetEffectivePower(), theirs.GetEffectiveToughness()));
            Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
            if (choice != 2) continue;

            Assert.Same(host, Assert.Single(Tokens(game, "Wicked")).AttachedTo);
            game.Leave(host, ZoneType.Graveyard);
            await game.ResolveAsync();
            Assert.Empty(Tokens(game, "Wicked"));
            Assert.Equal(20, game.Alice.LifeTotal);
            Assert.All(game.Players.Skip(1), player => Assert.Equal(19, player.LifeTotal));
        }
    }

    internal static bool HasComposedRole(string name) =>
        name is "Cut In" or "Twisted Fealty" or "Witch's Mark";

    internal static async Task PlaySpell(string name, int seats, bool decline = false)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        Table.Count();
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        // CR 601.2c: Cut In can name one creature for both uses of "target".
        var sameTarget = name == "Cut In" && seats == 4;
        var yours = (Permanent)game.Place(game.Alice, sameTarget ? "Colossal Dreadmaw" : "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
        var dead = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var discard = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var opponent = game.Players[^1];
        var one = game.Place(opponent, "Forest", ZoneType.Hand);
        var two = game.Place(opponent, "Island", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain", ZoneType.Library);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Plains");
        theirs.Tap();

        (string mana, object[] targets, string role, Permanent host) = name switch
        {
            "Become Brutes" => ("{1}{R}", Array.Empty<object>(), "Monster", yours),
            "Cut In" => ("{3}{R}", [sameTarget ? yours : theirs, yours], "Young Hero", yours),
            "Eriette's Whisper" => ("{3}{B}", [opponent, yours], "Wicked", yours),
            "Merciless Repurposing" => ("{4}{B}{B}", [theirs], "", yours),
            "Monstrous Rage" => ("R", [yours], "Monster", yours),
            "Return Triumphant" => ("{1}{W}", [dead], "Young Hero", dead),
            "Royal Treatment" => ("G", [yours], "Royal", yours),
            "Shatter the Oath" => ("{3}{B}{B}", [theirs, yours], "Wicked", yours),
            "Twisted Fealty" => ("{2}{R}", [theirs, yours], "Wicked", yours),
            "Witch's Mark" => ("{1}{R}", [yours], "Wicked", yours),
            "Glistening Dawn" => ("{2}{G}{G}", [], "", yours),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        if (name == "Become Brutes") game.Script(game.Alice).QueueTargets([yours, theirs]);
        if (name == "Witch's Mark")
        {
            game.Script(game.Alice).QueueYesNo(!decline);
            if (!decline) game.Script(game.Alice).QueueFromHand(discard);
        }
        // CR 601.2c: "up to one" creature for the Role, and none is named.
        if (name == "Twisted Fealty" && decline)
        {
            game.Script(game.Alice).QueueTargets([theirs]);
            game.Script(game.Alice).QueueTargets([]);
            (targets, role) = ([], "");
        }
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell, targets),
            $"{name} at {seats} seats. {string.Join("; ", game.Script(game.Alice).ActionsReversed)}");
        if (name == "Glistening Dawn") game.Place(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        if (role.Length != 0 && name != "Become Brutes")
        {
            var token = Assert.Single(Tokens(game, role));
            Assert.Same(host, token.AttachedTo);
            Assert.Same(game.Alice, token.Owner);
        }
        // CR 608.2c: the later token creation follows the first instruction's zone move.
        if (name is "Eriette's Whisper" or "Merciless Repurposing" or "Return Triumphant" or "Shatter the Oath")
        {
            var moved = name == "Eriette's Whisper" ? two : name == "Return Triumphant" ? dead : theirs;
            var tokenName = role.Length == 0 ? "Incubator Token" : role;
            var creation = moves.FindIndex(move => move.Card.Name == tokenName && move.ToZone == ZoneType.Battlefield);
            Assert.InRange(moves.FindIndex(move => move.Card == moved), 0, creation - 1);
        }
        switch (name)
        {
            case "Become Brutes":
                Assert.Equal(2, Tokens(game, "Monster").Length);
                foreach (var target in new[] { yours, theirs })
                {
                    Assert.Contains(Tokens(game, "Monster"), token => token.AttachedTo == target);
                    Assert.True(target.HasEffectiveKeyword("Haste"));
                }
                break;
            case "Cut In" when sameTarget:
                Assert.Equal(4, yours.MarkedDamage);
                Assert.Equal(0, theirs.MarkedDamage);
                break;
            case "Cut In":
            case "Shatter the Oath":
                Assert.Equal(ZoneType.Graveyard, theirs.Zone);
                break;
            case "Eriette's Whisper":
                Assert.Equal(ZoneType.Graveyard, one.Zone);
                Assert.Equal(ZoneType.Graveyard, two.Zone);
                break;
            case "Merciless Repurposing":
                Assert.Equal(ZoneType.Exile, theirs.Zone);
                Assert.Equal(3, Assert.Single(Tokens(game, "Incubator Token")).Counters.Count(CounterType.PlusOnePlusOne));
                break;
            case "Monstrous Rage":
                Assert.Equal((5, 3), (yours.GetEffectivePower(), yours.GetEffectiveToughness()));
                Assert.True(yours.HasEffectiveKeyword("Trample"));
                break;
            case "Return Triumphant":
                Assert.Equal(ZoneType.Battlefield, dead.Zone);
                break;
            case "Royal Treatment":
                Assert.True(yours.HasEffectiveKeyword("Hexproof"));
                break;
            case "Twisted Fealty":
                Assert.Same(game.Alice, theirs.Controller);
                Assert.True(theirs.HasEffectiveKeyword("Haste"));
                Assert.False(theirs.IsTapped);
                Assert.Equal(decline ? 0 : 1, Tokens(game, "Wicked").Length);
                break;
            case "Witch's Mark":
                Assert.Equal(decline ? ZoneType.Hand : ZoneType.Graveyard, discard.Zone);
                Assert.Equal(decline ? 4 : 2, game.Alice.Zones.Library.Count);
                break;
            case "Glistening Dawn":
                var tokens = Tokens(game, "Incubator Token");
                Assert.Equal(2, tokens.Length);
                Assert.All(tokens, token => Assert.Equal(3, token.Counters.Count(CounterType.PlusOnePlusOne)));
                break;
        }
    }
}
