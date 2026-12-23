using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The return line of every card the first return-to-hand slice made playable or rebuilt, on one board at two and four seats,
/// with the result written out by hand and not derived from the printed words. Then the cases that need a board of their own.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("results written by hand at two and four seats: whose hand, what may not be chosen, and a stolen source")]
public sealed class ReturnToHandCardsInAGameTests
{
    // Alice's side; the last seat owns the Corpse she controls. The two seats between them have the last line.
    private const string Corpse = "Walking Corpse";
    private static readonly string[] Mine = ["Grizzly Bears", "Fugitive Wizard", "Darksteel Relic", "Hardened Scales", "Plains"];
    private static readonly string[] Theirs = ["Hill Giant", "Elite Vanguard", "Air Elemental", "Memnite", "Glorious Anthem", "Island"];
    private static readonly string[] Between = ["Rumbling Baloth", "Ornithopter"];

    private const string AllCreatures =
        "Grizzly Bears, Fugitive Wizard, Walking Corpse, Hill Giant, Elite Vanguard, Air Elemental, Memnite, Rumbling Baloth, Ornithopter";

    private static TestGame Table(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Dictionary<string, Permanent> Board(TestGame game)
    {
        var board = new Dictionary<string, Permanent>(StringComparer.Ordinal);
        void Put(Player owner, string name)
        {
            var permanent = (Permanent)game.Place(owner, name);
            permanent.ClearSummoningSickness();
            board.Add(name, permanent);
        }

        var (you, foe) = (game.Players[0], game.Players[^1]);
        foreach (var name in Mine) Put(you, name);
        foreach (var name in Theirs) Put(foe, name);
        Put(foe, Corpse);
        game.Services.Effects.Register(ControlEffects.Gain(board[Corpse], you));
        for (var i = 1; i < game.Players.Count - 1; i++) Put(game.Players[i], Between[i - 1]);
        return board;
    }

    private static void ShouldHaveReturned(TestGame game, Dictionary<string, Permanent> board, string returned)
    {
        var expected = returned.Split(", ", StringSplitOptions.RemoveEmptyEntries).Where(board.ContainsKey);
        board.Where(entry => entry.Value.Zone != ZoneType.Battlefield).Select(entry => entry.Key).Should().BeEquivalentTo(expected);
        // CR 400.3: to the owner, whoever controlled it.
        foreach (var name in expected) board[name].Owner!.Zones.Hand.GetCards().Should().Contain(board[name]);
        game.Players.Sum(seat => seat.Zones.Hand.Count).Should().Be(expected.Count());
    }

    public static TheoryData<string, string, string, string> Groups() => new()
    {
        // card, mana at two seats, mana at four seats, what goes to hand
        { "Coastal Breach", "UCCCCC", "UCCC", AllCreatures + ", Darksteel Relic, Hardened Scales, Glorious Anthem" },
        { "Displacement Wave", "UUCC", "UUCC",
            "Grizzly Bears, Fugitive Wizard, Walking Corpse, Darksteel Relic, Hardened Scales, Elite Vanguard, Memnite, Ornithopter" },
        { "Evacuation", "UUCCC", "UUCCC", AllCreatures },
        { "Hibernation", "UCC", "UCC", "Grizzly Bears, Hardened Scales, Rumbling Baloth" },
        { "Inundate", "UUUCCC", "UUUCCC",
            "Grizzly Bears, Walking Corpse, Hill Giant, Elite Vanguard, Memnite, Rumbling Baloth, Ornithopter" },
        { "Part the Veil", "UCCC", "UCCC", "Grizzly Bears, Fugitive Wizard, Walking Corpse" },
        { "Rebuild", "UCC", "UCC", "Darksteel Relic, Memnite, Ornithopter" },
        { "Reduce to Dreams", "UUCCC", "UUCCC", "Darksteel Relic, Memnite, Ornithopter, Hardened Scales, Glorious Anthem" },
        { "Retract", "U", "U", "Darksteel Relic" },
        { "Sunder", "UUCCC", "UUCCC", "Plains, Island" },
        { "Upheaval", "UUCCCC", "UUCCCC",
            AllCreatures + ", Darksteel Relic, Hardened Scales, Glorious Anthem, Plains, Island" },
    };

    public static IEnumerable<object[]> AtBothTables(TheoryData<string, string, string, string> rows) =>
        rows.SelectMany(row => new[] { 2, 4 }.Select(seats => new object[] { row[0], seats == 2 ? row[1] : row[2], row[3], seats }));

    public static IEnumerable<object[]> GroupRows() => AtBothTables(Groups());

    [Theory]
    [MemberData(nameof(GroupRows))]
    public async Task AGroupSpell_ReturnsExactlyItsGroup(string name, string mana, string returned, int seats)
    {
        using var game = Table(seats);
        var board = Board(game);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        if (name == "Displacement Wave") game.Script(game.Alice).QueueX(2);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.ManaPool.Total.Should().Be(0);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        ShouldHaveReturned(game, board, returned);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Aetherize_ReturnsAStolenAttackerToItsOwner(int seats)
    {
        using var game = Table(seats);
        var attacker = game.Players[1];
        var own = (Permanent)game.Place(attacker, "Hill Giant");
        var stolen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, attacker));
        var home = (Permanent)game.Place(attacker, "Memnite");
        game.SetTurn(attacker);
        LiveAttack.Declare(attacker, game.Players[^1] == attacker ? game.Alice : game.Players[^1], [own, stolen]);
        game.AddMana(game.Alice, "UCCC");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Aetherize", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        attacker.Zones.Hand.GetCards().Should().Equal(own);
        game.Alice.Zones.Hand.GetCards().Should().Equal(stolen);
        home.Zone.Should().Be(ZoneType.Battlefield);
    }

    public static TheoryData<string, string, string, string> Chosen() => new()
    {
        // card, mana, what is chosen and returned, what may not be chosen
        { "Captivating Gyre", "UUCCCC", "Hill Giant, Walking Corpse, Grizzly Bears", "Darksteel Relic, Island" },
        { "Essence Fracture", "UUCCC", "Walking Corpse, Air Elemental", "Darksteel Relic, Glorious Anthem" },
        { "Floodwaters", "UUCCCC", "Hill Giant, Fugitive Wizard", "Hardened Scales, Plains" },
        { "Into the Void", "UCCC", "Walking Corpse, Hill Giant", "Darksteel Relic, Island" },
        // Affinity for artifacts: the Relic is hers, the Memnite is not.
        { "Into Thin Air", "UCCCC", "Memnite", "Hill Giant, Glorious Anthem, Island" },
        { "Step Through", "UUCCC", "Elite Vanguard, Walking Corpse", "Glorious Anthem, Plains" },
        { "Undo", "UUC", "Grizzly Bears, Hill Giant", "Darksteel Relic, Island" },
        { "Waterwhirl", "UUCCCC", "Memnite, Walking Corpse", "Hardened Scales, Island" },
        // Activated from the battlefield.
        { "Aegis Automaton", "WCCCC", "Walking Corpse", "Hill Giant, Darksteel Relic, Aegis Automaton" },
        { "Aether Spellbomb", "U", "Walking Corpse", "Darksteel Relic, Island" },
        { "Angelic Shield", "", "Hill Giant", "Darksteel Relic, Glorious Anthem" },
        { "Coastal Drake", "UC", "Kavu Climber", "Hill Giant, Grizzly Bears, Coastal Drake" },
        { "Escape Routes", "UCC", "Walking Corpse", "Grizzly Bears, Elite Vanguard, Fugitive Wizard" },
        { "Kami of Twisted Reflection", "", "Walking Corpse", "Hill Giant, Darksteel Relic" },
        { "Karakas", "", "Thalia, Guardian of Thraben", "Hill Giant, Grizzly Bears, Karakas" },
        { "Neurok Replica", "UC", "Air Elemental", "Darksteel Relic, Plains" },
        { "Prehistoric Pet", "WC", "Walking Corpse", "Hill Giant, Darksteel Relic, Prehistoric Pet" },
        { "Razorfin Abolisher", "UC", "Hill Giant", "Grizzly Bears, Air Elemental, Razorfin Abolisher" },
        { "Rescue Girl, First Responder", "", "Plains", "Hill Giant, Island, Rescue Girl, First Responder" },
        { "Riptide Laboratory", "UC", "Fugitive Wizard", "Grizzly Bears, Merfolk Looter, Riptide Laboratory" },
        { "Seal of Removal", "", "Walking Corpse", "Darksteel Relic, Island" },
        { "Shi'ar Soldier", "U", "Hardened Scales", "Hill Giant, Island, Shi'ar Soldier" },
        { "Spectral Shepherd", "UC", "Lantern Spirit", "Grizzly Bears, Blinking Spirit" },
        { "Sunscape Master", "UU", "Air Elemental", "Darksteel Relic, Plains" },
        { "Temporal Adept", "UUU", "Island", "" },
        { "Vedalken Mastermind", "U", "Walking Corpse", "Hill Giant, Island, Glorious Anthem" },
    };

    public static IEnumerable<object[]> ChosenRows() =>
        Chosen().SelectMany(row => new[] { 2, 4 }.Select(seats => new object[] { row[0], row[1], row[2], row[3], seats }));

    // The names of a row, read from the longest: two of them have a comma.
    private static List<string> Names(string list, IEnumerable<string> known)
    {
        var names = new List<string>();
        foreach (var name in known.OrderByDescending(name => name.Length))
            if (list.Contains(name, StringComparison.Ordinal))
            {
                names.Add(name);
                list = list.Replace(name, "", StringComparison.Ordinal);
            }
        list.Trim(',', ' ').Should().BeEmpty("every name of the row is on the board");
        return names;
    }

    [Theory]
    [MemberData(nameof(ChosenRows))]
    public async Task TheChosenPermanents_AreReturned_AndNoOthers(string name, string mana, string chosen, string refused, int seats)
    {
        using var game = Table(seats);
        var board = Board(game);
        var foe = game.Players[^1];
        void Add(Player player, string extra)
        {
            board.Add(extra, (Permanent)game.Place(player, extra));
            board[extra].ClearSummoningSickness();
        }

        if (name == "Coastal Drake") Add(foe, "Kavu Climber");
        if (name == "Karakas") Add(foe, "Thalia, Guardian of Thraben");
        if (name == "Riptide Laboratory") Add(foe, "Merfolk Looter");
        if (name == "Spectral Shepherd") { Add(game.Alice, "Lantern Spirit"); Add(foe, "Blinking Spirit"); }
        if (name == "Razorfin Abolisher") CountersService.Add(board["Hill Giant"], CounterType.PlusOnePlusOne, 1);
        var spell = EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine is "Sorcery" or "Instant";
        var card = (Card)game.Place(game.Alice, name, spell ? ZoneType.Hand : ZoneType.Battlefield);
        if (card is Permanent source)
        {
            board.Add(name, source);
            source.ClearSummoningSickness();
        }

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var targets = Names(chosen, board.Keys).Select(target => board[target]).ToArray();
        var no = Names(refused, board.Keys).Select(target => board[target]).ToArray();
        game.Script(game.Alice).QueueTargets(targets);
        var ability = card.Abilities.OfType<ActivatedAbility>().LastOrDefault(a => a.TargetRequests.Count == 1);

        (spell ? await game.CastAsync(game.Alice, card) : await game.ActivateAsync(game.Alice, ability!)).Should().BeTrue();
        var offered = game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates;
        offered.Should().Contain(targets);
        offered.Intersect(no).Should().BeEmpty();
        if (name == "Temporal Adept") offered.Should().Contain(board.Values, "any permanent, itself too");
        game.Alice.ManaPool.Total.Should().Be(0);
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!.Split('\n').Last(line => line.Contains("eturn", StringComparison.Ordinal));
        if (!spell && printed.Contains("{T}", StringComparison.Ordinal)) board[name].IsTapped.Should().BeTrue();
        if (printed.StartsWith("Sacrifice", StringComparison.Ordinal) || printed.Contains(", Sacrifice this", StringComparison.Ordinal))
        {
            card.Zone.Should().Be(ZoneType.Graveyard, "the cost is paid as it is activated");
            board.Remove(name);
        }

        await game.ResolveAsync();

        ShouldHaveReturnedExactly(game, board, targets);
    }

    private static void ShouldHaveReturnedExactly(TestGame game, Dictionary<string, Permanent> board, Permanent[] returned)
    {
        board.Values.Where(permanent => permanent.Zone != ZoneType.Battlefield).Should().BeEquivalentTo(returned, o => o.ComparingByValue<Permanent>());
        foreach (var permanent in returned) permanent.Owner!.Zones.Hand.GetCards().Should().Contain(permanent, "CR 400.3");
    }

    public static IEnumerable<object[]> SelfRows() => new (string Name, string Mana)[]
    {
        ("Arcanis the Omnipotent", "UUCC"), ("Batterskull", "CCC"), ("Blinking Spirit", ""), ("Conviction", "W"), ("Darting Merfolk", "U"),
        ("Fleeting Image", "UC"), ("Lantern Spirit", "U"), ("Oboro, Palace in the Clouds", "C"), ("Savage Knuckleblade", "UCC"),
        ("Shimmering Wings", "U"), ("Sliptide Serpent", "UCCC"), ("Stormwatch Eagle", ""), ("Viscerid Armor", "UC"), ("Whip Silk", "G"),
        ("Wingspan Stride", "UCC"),
    }.SelectMany(row => new[] { 2, 4 }.Select(seats => new object[] { row.Name, row.Mana, seats }));

    /// <summary>A player who has taken the card activates it: it goes to its owner's hand, not to theirs (CR 109.5, 400.3).
    /// A second activation of the same object then does nothing.</summary>
    [Theory]
    [MemberData(nameof(SelfRows))]
    public async Task AStolenSource_ReturnsToItsOwnersHand(string name, string mana, int seats)
    {
        using var game = Table(seats);
        var board = Board(game);
        var owner = game.Players[^1];
        var source = (Permanent)game.Place(owner, name);
        source.ClearSummoningSickness();
        if (source.HasSubtype(CardSubtype.Aura)) source.AttachTo(board["Hill Giant"]);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        game.SetTurn(owner);
        var ability = source.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Definition is Majik.Core.Definitions.ActivatedAbilityDef
                { Effect: Majik.Core.Definitions.EffectDef.ReturnSelfToOwnersHand });

        for (var i = 0; i < 2; i++)
        {
            if (name == "Stormwatch Eagle") game.Place(game.Alice, "Swamp");
            game.AddMana(game.Alice, mana);
            (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue("at instant speed on another player's turn");
        }

        await game.ResolveAsync();

        owner.Zones.Hand.GetCards().Should().Equal(source);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Services.Stack.GetAll().Should().BeEmpty();
        board.Values.Count(permanent => permanent.Zone != ZoneType.Battlefield)
            .Should().Be(name == "Stormwatch Eagle" ? 1 : 0, "only a land paid for the Eagle");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WatchersThatLeaveTogether_SeeEachOther(int seats)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        // "Whenever Vela or another creature you control leaves the battlefield, each opponent loses 1 life."
        var hers = game.Place(game.Alice, "Vela the Night-Clad");
        var theirs = game.Place(foe, "Vela the Night-Clad");
        // "Whenever a token you control leaves the battlefield, each opponent loses 1 life and you gain 1 life."
        var nightblade = (Permanent)game.Place(game.Alice, "Nadier's Nightblade");
        var token = TokenFactory.CreateCopies((Permanent)game.Place(game.Alice, "Memnite"), game.Alice, 1, game.Services.Zones).Single();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUCCC");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Evacuation", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        // CR 603.10a: Alice's Vela sees herself, the Nightblade, the Memnite and the token leave; the Nightblade sees the token; the
        // other Vela sees only herself.
        new[] { hers, theirs, nightblade }.Should().OnlyContain(card => card.Zone == ZoneType.Hand);
        token.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(20 - 1 + 1);
        foe.LifeTotal.Should().Be(20 - 4 - 1);
        foreach (var other in game.Players.Skip(1).Take(seats - 2)) other.LifeTotal.Should().Be(20 - 4 - 1 - 1);
    }

    [Fact]
    public async Task Hibernation_FindsGreenByEveryMeansAColourIsPrinted()
    {
        using var game = new TestGame();
        var green = new[]
        {
            (Permanent)game.Place(game.Bob, "Burning-Tree Emissary"), (Permanent)game.Place(game.Alice, "Coiling Oracle"),
            (Permanent)game.Place(game.Bob, new Creature("Phyrexian Fixture", "{G/P}", 1, 1)),
            (Permanent)game.Place(game.Bob, "Hardened Scales"),
        };
        var saproling = (Permanent)game.Place(game.Bob, new Creature("Saproling", "", 1, 1));
        saproling.SetTokenColors([ManaColor.Green]);
        var stays = new[] { "Hill Giant", "Forest", "Memnite", "Air Elemental" }.Select(name => game.Place(game.Bob, name)).ToList();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UCC");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Hibernation", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        // CR 105.2, 107.4e, 107.4f: hybrid, gold and Phyrexian symbols; CR 105.2c: a Forest is no green permanent.
        green.Append(saproling).Should().OnlyContain(permanent => permanent.Zone != ZoneType.Battlefield);
        stays.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HexproofShroudAndProtection_StopATarget_NotAGroup(int seats)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var hexproof = (Permanent)game.Place(foe, "Gladecover Scout");
        var shroud = (Permanent)game.Place(foe, "Blurred Mongoose");
        var fromBlue = (Permanent)game.Place(foe, "Yavimaya Barbarian");
        var own = (Permanent)game.Place(game.Alice, "Gladecover Scout");
        var plain = (Permanent)game.Place(foe, "Hill Giant");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUCC");
        async Task<IReadOnlyList<object>> Offered(ActivatedAbility ability)
        {
            game.Script(game.Alice).QueueTargets([plain]);
            (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
            return game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates;
        }
        ActivatedAbility Bounce(string name) => game.Place(game.Alice, name).Abilities.OfType<ActivatedAbility>()
            .Single(ability => ability.TargetRequests.Count == 1);

        // A blue source and a colourless one (CR 702.11b, 702.16b, 702.18a).
        var blue = await Offered(Bounce("Seal of Removal"));
        var colourless = await Offered(Bounce("Neurok Replica"));

        blue.Should().Contain([own, plain]).And.NotContain([hexproof, shroud, fromBlue]);
        colourless.Should().Contain([own, plain, fromBlue]).And.NotContain([hexproof, shroud]);
        await game.ResolveAsync();
        game.AddMana(game.Alice, "UUCCC");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Evacuation", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        new[] { hexproof, shroud, fromBlue, own }.Should().OnlyContain(creature => creature.Zone == ZoneType.Hand);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task AStolenCommander_IsItsOwnersToPlace(int seats, bool toCommandZone)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 30).ToArray(), Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, format: GameFormat.Commander, dave: seats > 3 ? seat : null);
        var owner = game.Players[^1];
        var commander = (Permanent)game.CommandersOf(owner)[0];
        game.Place(owner, commander);
        game.Services.Effects.Register(ControlEffects.Gain(commander, game.Alice));
        var karakas = game.Place(game.Alice, "Karakas");
        game.SetTurn(game.Alice);
        game.Script(owner).QueueYesNo(toCommandZone);

        (await game.ActivateAsync(game.Alice, karakas.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1), commander))
            .Should().BeTrue();
        await game.ResolveAsync();

        // CR 903.9b: its owner is asked, and nobody else.
        game.Script(owner).YesNoAsked.Should().ContainSingle();
        game.Players.Where(player => player != owner).Should().OnlyContain(player => game.Script(player).YesNoAsked.Count == 0);
        commander.Zone.Should().Be(toCommandZone ? ZoneType.Command : ZoneType.Hand);
        (toCommandZone ? owner.Zones.Command : owner.Zones.Hand).GetCards().Should().Contain(commander);
    }

    [Theory]
    [InlineData("Captivating Gyre", 0)]
    [InlineData("Captivating Gyre", 1)]
    [InlineData("Captivating Gyre", 2)]
    [InlineData("Floodwaters", 0)]
    [InlineData("Waterwhirl", 1)]
    [InlineData("Into the Void", 0)]
    public async Task UpToN_MayBeFewer(string name, int count)
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUCCCC");
        game.Script(game.Alice).QueueTargets(creatures[..count]);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, name, ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        creatures.Count(creature => creature.Zone == ZoneType.Hand).Should().Be(count);
    }

    [Fact]
    public async Task TwoTargets_NeedTwoCreatures()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUC");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Undo", ZoneType.Hand))).Should().BeFalse("CR 601.2c");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Batterskull_Returned_LeavesItsGermToDie_AndIsCastAgainForAnother(int seats)
    {
        using var game = Table(seats);
        var skull = (Permanent)game.Place(game.Alice, "Batterskull", ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(game.Alice);
        for (var i = 1; i <= 2; i++)
        {
            game.AddMana(game.Alice, "CCCCC");
            (await game.CastAsync(game.Alice, skull)).Should().BeTrue();
            await game.ResolveAsync();
            var germ = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().ContainSingle().Subject;
            (germ.BasePower, germ.BaseToughness, germ.GetPower(), germ.GetToughness()).Should().Be((0, 0, 4, 4));
            skull.AttachedTo.Should().BeSameAs(germ, "CR 702.92a");
            CombatAbilities.HasVigilance(germ).Should().BeTrue();
            CombatAbilities.HasLifelink(germ).Should().BeTrue();

            game.AddMana(game.Alice, "CCC");
            (await game.ActivateAsync(game.Alice, skull.Abilities.OfType<ActivatedAbility>()
                .Single(a => a.TargetRequests.Count == 0))).Should().BeTrue();
            await game.ResolveAsync();

            skull.Zone.Should().Be(ZoneType.Hand);
            germ.Zone.Should().NotBe(ZoneType.Battlefield, "a 0/0 (CR 704.5f)");
            moves.Count(move => ReferenceEquals(move.Card, germ) && move.ToZone == ZoneType.Graveyard).Should().Be(1);
        }
    }

    [Fact]
    public async Task Evacuation_TakesTheGerm_AndLeavesTheEquipment()
    {
        using var game = new TestGame();
        var skull = (Permanent)await game.EnterAsync(game.Alice, "Batterskull");
        await game.ResolveAsync();
        var germ = (Permanent)skull.AttachedTo!;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUCCC");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Evacuation", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        // CR 111.7, 704.5d, 704.5n.
        skull.Zone.Should().Be(ZoneType.Battlefield);
        skull.AttachedTo.Should().BeNull();
        germ.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task AetherSpellbomb_IsSacrificedEvenIfItsTargetIsGone()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var bomb = game.Place(game.Alice, "Aether Spellbomb");
        game.AddMana(game.Alice, "U");
        (await game.ActivateAsync(game.Alice, bomb.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1), bears))
            .Should().BeTrue();
        game.Leave(bears, ZoneType.Graveyard);

        await game.ResolveAsync();

        bomb.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard, "CR 608.2b");
    }
}
