using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Whole turns of both bots with the cards that take control: when they cast, what they take, and what they do
/// with a borrowed creature before it goes back.</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("whole turns of both bots: when each card is cast, what it takes and never the bot's own permanent")]
public sealed class GainControlPlayInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ["Mountain", "Mountain", "Mountain"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static void Lands(TestGame game, string name, int count)
    {
        for (var i = 0; i < count; i++) Put(game, game.Alice, name);
    }

    private static void Seat(TestGame game, bool client) => game.SetAgent(game.Alice, client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 31, Strategy: "heuristic"))
        : new HeuristicBotAgent());

    public static TheoryData<bool, int> Bots => new() { { false, 2 }, { true, 2 }, { false, 4 }, { true, 4 } };

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABorrowedCreatureAttacksAndThenPaysTheSacrificeOutlet(bool client, int seats)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var giant = Put(game, foe, "Hill Giant");
        giant.Tap();
        Put(game, game.Alice, "Viscera Seer");
        Lands(game, "Mountain", 3);
        game.Place(game.Alice, "Threaten", ZoneType.Hand);
        Seat(game, client);
        var casts = new List<StepStateType?>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(_ => casts.Add(game.Context().CurrentPhase));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([StepStateType.PreCombatMain], casts);
        Assert.True(game.Players.Skip(1).Sum(player => 20 - player.LifeTotal) >= 3);
        Assert.Equal(ZoneType.Graveyard, giant.Zone);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task NothingIsBorrowedWithoutAUseAndNeverYourOwn(bool client, int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, "Wall of Frost");
        Put(game, game.Players[^1], "Wall of Frost");
        Lands(game, "Mountain", 3);
        game.Place(game.Alice, "Threaten", ZoneType.Hand);
        Seat(game, client);
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(casts);
    }

    public static TheoryData<string, string, bool> SpellsOnBothBots()
    {
        var rows = new TheoryData<string, string, bool>();
        foreach (var (name, lands) in new[]
        {
            ("Blind with Anger", "Mountain"), ("Bloody Betrayal", "Mountain"), ("Claim the Firstborn", "Mountain"), ("Dominate", "Island"),
            ("Entrancing Melody", "Island"), ("Hijack", "Mountain"), ("Invoke the Winds", "Island"), ("Involuntary Employment", "Mountain"),
            ("Kari Zev's Expertise", "Mountain"), ("Malevolent Whispers", "Mountain"), ("Mark of Mutiny", "Mountain"),
            ("Metallic Mastery", "Mountain"), ("Pack's Betrayal", "Mountain"), ("Portent of Betrayal", "Mountain"),
            ("Ritual of the Machine", "Swamp"), ("Sibling Rivalry", "Mountain"), ("Threaten", "Mountain"), ("Wrangle", "Mountain"),
        })
        foreach (var client in new[] { false, true })
            rows.Add(name, lands, client);
        return rows;
    }

    [Theory]
    [MemberData(nameof(SpellsOnBothBots))]
    public async Task EachSpellTakesAnOpponentsPermanentAndNeverTheBotsOwn(string name, string land, bool client)
    {
        foreach (var opposing in new[] { true, false })
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            // Mana value 3 and power 3 or less fit every printed restriction; the artifact is for Metallic Mastery.
            var kind = name == "Metallic Mastery" ? "Pilgrim's Eye" : "Gray Ogre";
            var own = Put(game, game.Alice, kind == "Gray Ogre" ? "Hill Giant" : "Myr Enforcer");
            own.Tap();
            Put(game, game.Alice, "Memnite");
            var theirs = opposing ? Put(game, game.Players[^1], kind) : null;
            theirs?.Tap();
            Lands(game, land, 7);
            game.Place(game.Alice, name, ZoneType.Hand);
            Seat(game, client);
            var aims = new List<object>();
            game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
            {
                if (cast.Spell.Card.Name == name) aims.AddRange(((Majik.Core.Spells.Spell)cast.Spell).ChosenTargets);
            });

            await game.RunTurnAsync(game.Alice);

            Assert.True(theirs is null ? aims.Count == 0 : aims is [var aim] && ReferenceEquals(aim, theirs),
                $"{name} at {seats} seats: {string.Join(", ", aims)}");
            Assert.Same(game.Alice, own.Controller);
            Assert.Equal(ZoneType.Battlefield, own.Zone);
        }
    }

    [Theory]
    [InlineData(false, 2, "Entrancing Melody", 8, "Craw Wurm")]
    [InlineData(true, 2, "Entrancing Melody", 8, "Craw Wurm")]
    [InlineData(false, 4, "Entrancing Melody", 6, "Hill Giant")]
    [InlineData(true, 4, "Entrancing Melody", 6, "Hill Giant")]
    [InlineData(false, 4, "Dominate", 9, "Craw Wurm")]
    [InlineData(true, 4, "Dominate", 9, "Craw Wurm")]
    [InlineData(false, 2, "Dominate", 7, "Hill Giant")]
    [InlineData(true, 2, "Dominate", 7, "Hill Giant")]
    public async Task XIsChosenForTheBestCreatureTheBotCanPayFor(bool client, int seats, string name, int lands, string wanted)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var board = new[] { "Llanowar Elves", "Grizzly Bears", "Hill Giant", "Craw Wurm" }.Select(card => Put(game, foe, card)).ToArray();
        Lands(game, "Island", lands);
        game.Place(game.Alice, name, ZoneType.Hand);
        Seat(game, client);
        ChooseNumber? number = null;
        game.Services.Decisions.Decided += entry => number = entry.Decision as ChooseNumber ?? number;
        var casts = new List<SpellCastEvent>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell.Card.Name == name) casts.Add(cast);
        });

        await game.RunTurnAsync(game.Alice);

        var taken = Assert.Single(board, creature => creature.Controller == game.Alice);
        Assert.Equal(wanted, taken.Name);
        var announced = Assert.Single(casts).Spell.ChosenX;
        Assert.NotNull(announced);
        Assert.NotNull(number);
        Assert.True(number.Check(announced.Value).IsLegal);
        var manaValue = CurrentCharacteristics.ManaValue(taken);
        Assert.True(name == "Dominate" ? manaValue <= announced : manaValue == announced);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task TheObligatorBotPaysItsLastManaForTheWinningAttack(bool client, int seats)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var giant = Put(game, foe, "Hill Giant");
        foreach (var player in game.Players.Skip(1)) player.LifeTotal = 6;
        Lands(game, "Mountain", 4);
        Put(game, game.Alice, "Wastes");
        game.Place(game.Alice, "Eldrazi Obligator", ZoneType.Hand);
        // No land drop: the mana is exactly enough.
        foreach (var land in game.Alice.Zones.Library.GetCards().ToArray())
            game.Services.Zones.MoveCard(land, ZoneType.Library, ZoneType.Exile);
        game.Place(game.Alice, "Craw Wurm", ZoneType.Library);
        Seat(game, client);

        await game.RunTurnAsync(game.Alice);

        Assert.Contains(game.Players, player => player.HasLost || player.LifeTotal <= 0);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task APermanentGrantTakesTheBestOfAnyOpponent(bool client, int seats)
    {
        foreach (var (name, mana, wanted, others) in new[]
        {
            ("Mind Flayer", 5, "Craw Wurm", new[] { "Llanowar Elves" }),
            ("Sower of Temptation", 4, "Craw Wurm", ["Llanowar Elves"]),
            ("Dragonlord Silumgar", 6, "Jace Beleren", ["Llanowar Elves"]),
            ("Master Thief", 4, "Wurmcoil Engine", ["Ornithopter"]),
        })
        {
            using var game = Seats(seats);
            var best = name == "Dragonlord Silumgar"
                ? (Permanent)await game.EnterAsync(game.Players[^1], wanted) : Put(game, game.Players[^1], wanted);
            foreach (var other in others) Put(game, game.Bob, other);
            var own = Put(game, game.Alice, "Colossus of Sardia");
            Lands(game, name == "Dragonlord Silumgar" ? "Underground Sea" : "Island", mana);
            game.Place(game.Alice, name, ZoneType.Hand);
            Seat(game, client);

            await game.RunTurnAsync(game.Alice);

            Assert.True(best.Controller == game.Alice, $"{name} did not take {wanted}");
            Assert.Same(game.Alice, own.Controller);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task TheExpertiseBorrowsAndCastsTheFreeSpell(bool client, int seats)
    {
        using var game = Seats(seats);
        var giant = Put(game, game.Players[^1], "Hill Giant");
        Lands(game, "Mountain", 3);
        game.Place(game.Alice, "Kari Zev's Expertise", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        Seat(game, client);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Equal(3, game.Players.Skip(1).Sum(player => 20 - player.LifeTotal));
        Assert.Same(game.Players[^1], giant.Controller);
    }
}
