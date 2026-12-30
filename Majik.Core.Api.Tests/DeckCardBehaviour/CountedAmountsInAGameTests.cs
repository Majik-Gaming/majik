using System.Text.Json;
using Majik.Core.Api.Tests.WholeCards;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The cards whose own size or own bonus is counted from the game, each on a board that holds some of everything that is
/// counted, at two and four seats (CR 208.2a, 604.3, 611.3a, 613.4).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CountedSizeFamily.FamilyName, SelfCountBonusFamily.FamilyName)]
public sealed class CountedAmountsInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    private static IEnumerable<string> ClaimedCards() =>
        FamilyRegistry.LineFamily(CountedSizeFamily.FamilyName).PlayedCards()
            .Concat(FamilyRegistry.LineFamily(SelfCountBonusFamily.FamilyName).PlayedCards()).Distinct(StringComparer.Ordinal);

    private static bool GetsOnePowerPerLand(string card) =>
        EmbeddedCardRepository.Shared.GetByName(card)?.OracleText?.Contains(" gets +1/+0 for each land you control.",
            StringComparison.Ordinal) == true;

    private static IEnumerable<string> CardsWithExpectedSize() => Sizes.Keys
        .Concat(ClaimedCards()).Distinct(StringComparer.Ordinal);

    public static IPlaysLine LineGame => new CardLineGame(CountedSizeGame.Play);

    // Each card's size on the board of Board(), worked out by hand from that board and the card's printed line.
    private static readonly IReadOnlyDictionary<string, (int Power, int Toughness)> Sizes =
        GuardExpectations.Rows("counted.size")
            // OfOrFirst uses the first card when a filtered run lists none of these cards.
            .OrderBy(row => row.Key != "Outcaster Greenblade")
            .ToDictionary(row => row.Key,
                row => (row.Value[0].GetInt32(), row.Value[1].GetInt32()), StringComparer.Ordinal);

    public static TheoryData<string, int> EveryCardAtTwoAndFourSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in CardFilter.Current.OfOrFirst(CardsWithExpectedSize(), name => name))
        {
            data.Add(card, 2);
            data.Add(card, 4);
        }
        return data;
    }

    [Fact]
    public void TheGamesPlayEveryCardTheFamiliesClaim() => AssertSame(
        CardsWithExpectedSize(), ClaimedCards());

    private static void AssertSame(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var wrong = expected.Except(actual).Select(c => "-" + c).Concat(actual.Except(expected).Select(c => "+" + c)).ToArray();
        Assert.True(wrong.Length == 0, $"{string.Join(", ", wrong)}. A card marked - has a size row and neither family"
            + $" claims it. {GuardExpectations.Format("counted.size", GuardExpectations.SizeExample)}");
    }

    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task TheCardHasTheSizeItsCountSays(string name, int seats)
    {
        if (!Sizes.ContainsKey(name) && !GetsOnePowerPerLand(name))
        {
            var lines = FamilyRegistry.LineFamily(CountedSizeFamily.FamilyName).LinesOf(name)
                .Concat(FamilyRegistry.LineFamily(SelfCountBonusFamily.FamilyName).LinesOf(name));
            await CountedSizeGame.PlayAtSeats(name, lines, seats);
            return;
        }

        using var game = Board(seats);
        // A real move: a card built by its own factory registers its effect when it enters.
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);

        var expected = Sizes.TryGetValue(name, out var fixedSize)
            ? fixedSize
            : (card.BasePower + 3, card.BaseToughness); // The fixture has three lands of the card's controller.
        var size = Size(card);
        Assert.True(expected == size, $"{name}: power and toughness {size}, expected {expected}."
            + $" {GuardExpectations.Format("counted.size", GuardExpectations.SizeExample)}");
        // The layer board, which a payment search reads, works the same size out from the data of the count.
        var row = Majik.Core.Layers.Legacy.LegacyBoard.Capture(game.Game).Compute()[card.Ref];
        Assert.Equal(expected, (row.Power, row.Toughness));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDourbarkCountsForestsAndTreefolkAndTramplesBesideAnotherTreefolk(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Dungrove Elder");
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var dual = game.Place(game.Alice, "Stomping Ground");
        var dourbark = (Creature)game.Place(game.Alice, "Dauntless Dourbark", ZoneType.Hand);

        // CR 604.3: in hand and on the stack it counts the two Forests and not itself, which is no permanent there.
        Assert.Equal((2, 2), dourbark.CardPowerAndToughness());
        game.AddMana(game.Alice, "{3}{G}");
        Assert.True(await game.CastAsync(game.Alice, dourbark));
        Assert.Equal((2, 2), dourbark.CardPowerAndToughness());
        await game.ResolveAsync();
        AssertDourbark(3, trample: false); // an opponent's Forest and Treefolk count for nothing

        var elder = game.Place(game.Alice, "Dungrove Elder");
        AssertDourbark(4, trample: true);
        game.Leave(dual, ZoneType.Graveyard);
        AssertDourbark(3, trample: true);
        game.Leave(elder, ZoneType.Graveyard);
        AssertDourbark(2, trample: false);

        // A permanent that is both a Forest and a Treefolk is in each of the two counts.
        game.Services.Effects.Register(TypeEffects.AddType(forest, CardType.Creature));
        AssertDourbark(2, trample: false);
        game.Services.Effects.Register(TypeEffects.AddSubtype(forest, CardSubtype.Treefolk));
        AssertDourbark(3, trample: true);

        // CR 109.5: under Bob's control it counts his Forest and his Elder.
        game.Services.Effects.Register(ControlEffects.Gain(dourbark, game.Bob));
        AssertDourbark(3, trample: true);
        game.Leave(game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Dungrove Elder"), ZoneType.Exile);
        AssertDourbark(2, trample: false);

        void AssertDourbark(int size, bool trample)
        {
            Assert.Equal((size, size), Size(dourbark));
            Assert.Equal(trample, dourbark.HasEffectiveKeyword("Trample"));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCountFollowsTheControllerAndTheBoard(int seats)
    {
        using var game = Board(seats);
        var warlord = (Creature)game.Place(game.Alice, "Keldon Warlord");
        Assert.Equal((7, 7), Size(warlord));

        // CR 109.5: "you" is the controller. Bob has Llanowar Elves, Typhoid Rats, Goblin Guide, Ornithopter.
        game.Services.Effects.Register(ControlEffects.Gain(warlord, game.Bob));
        Assert.Equal((5, 5), Size(warlord));

        // A creature that stops being counted and one that starts.
        var bear = game.Game.PlayersAsSetUp[1].Zones.Battlefield.CardsView.OfType<Creature>().First(c => c.Name == "Typhoid Rats");
        game.Leave(bear, ZoneType.Exile);
        Assert.Equal((4, 4), Size(warlord));
        var land = game.Game.PlayersAsSetUp[1].Zones.Battlefield.CardsView.OfType<Permanent>().First(c => c.Name == "Forest");
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        Assert.Equal((5, 5), Size(warlord));
    }

    [Fact]
    public async Task TokensAreCountedAsTheCreaturesTheyAre()
    {
        using var game = Board(2);
        var squadron = (Creature)game.Place(game.Alice, "Battle Squadron");
        var alarm = game.Place(game.Alice, "Raise the Alarm", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{W}");
        Assert.True(await game.CastAsync(game.Alice, alarm));
        await game.ResolveAsync();

        Assert.Equal((10, 10), Size(squadron));
    }

    [Fact]
    public void TheDefinedSizeWorksInEveryZoneAndTheBonusOnlyOnTheBattlefield()
    {
        using var game = Board(2);
        var yeti = (Creature)game.Place(game.Alice, "Sylvan Yeti", ZoneType.Hand);
        var terravore = (Creature)game.Place(game.Alice, "Terravore", ZoneType.Graveyard);
        var scout = (Creature)game.Place(game.Alice, "Kavu Scout", ZoneType.Hand);

        // CR 604.3: the hand holds its three cards, the Yeti and the Scout.
        Assert.Equal((5, 4), yeti.CardPowerAndToughness());
        Assert.Equal((1, 1), terravore.CardPowerAndToughness());
        // CR 113.6: "gets +1/+0" is no characteristic-defining ability.
        Assert.Equal((0, 2), scout.CardPowerAndToughness());
    }

    [Fact]
    public void AGraveyardCountOfNothingIsZeroAndTheCreatureDies()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var engine = (Creature)game.Place(game.Alice, "Nightstalker Engine");
        var terravore = (Creature)game.Place(game.Alice, "Terravore");
        Assert.Equal((1, 3), Size(engine));

        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);

        Assert.Equal((0, 3), Size(engine));
        Assert.Equal((0, 0), Size(terravore));
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, terravore.Zone);
        Assert.Equal(ZoneType.Battlefield, engine.Zone);
    }

    [Theory]
    // Nothing on Board() is counted for these, so each gets one thing that is.
    [InlineData("Adelbert Steiner", "Bonesplitter", false, 3, 2)]
    [InlineData("Outcaster Greenblade", "Sunscorched Desert", false, 2, 3)]
    [InlineData("Aura Gnarlid", "Pacifism", false, 3, 3)]
    [InlineData("Borderland Behemoth", "Hill Giant", false, 8, 8)]
    [InlineData("Champion of the Flame", "Bonesplitter", true, 5, 3)]
    [InlineData("Goblin Gaveleer", "Bonesplitter", true, 5, 1)]
    [InlineData("Uril, the Miststalker", "Pacifism", true, 7, 7)]
    [InlineData("Serpent of the Endless Sea", "Island", false, 1, 1)]
    [InlineData("Tempest Djinn", "Island", false, 1, 4)]
    [InlineData("Graceblade Artisan", "Pacifism", true, 4, 5)]
    [InlineData("Loxodon Punisher", "Bonesplitter", true, 6, 4)]
    [InlineData("Myr Adapter", "Bonesplitter", true, 4, 2)]
    [InlineData("Militant Inquisitor", "Bonesplitter", false, 3, 3)]
    [InlineData("Yavimaya Enchantress", "Glorious Anthem", false, 4, 4)]
    public void TheCountRisesWithOneMoreCountedThing(string name, string counted, bool attached, int power, int toughness)
    {
        using var game = Board(2);
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);
        var added = (Permanent)game.Place(game.Alice, counted);
        if (attached) added.AttachTo(card);

        Assert.Equal((power, toughness), Size(card));
    }

    [Fact]
    public void ASorceryCardInAnyGraveyardIsCounted()
    {
        using var game = Board(2);
        var magnivore = (Creature)game.Place(game.Alice, "Magnivore", ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, magnivore);
        game.Place(game.Bob, "Divination", ZoneType.Graveyard);

        Assert.Equal((1, 1), Size(magnivore));
    }

    [Fact]
    public void AnAuraAttachedToTheSourceCountsAndOneElsewhereDoesNot()
    {
        using var game = new TestGame();
        var wombat = (Creature)game.Place(game.Alice, "Rabid Wombat");
        var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var mine = (Permanent)game.Place(game.Alice, "Pacifism");
        var other = (Permanent)game.Place(game.Alice, "Pacifism");
        mine.AttachTo(wombat);
        other.AttachTo(bears);

        Assert.Equal((2, 3), Size(wombat));
    }

    [Fact]
    public async Task ASourceThatLeavesAnswersWithItsLastSize()
    {
        using var game = Board(2);
        var warlord = (Creature)game.Place(game.Alice, "Keldon Warlord");
        var swords = game.Place(game.Bob, "Swords to Plowshares", ZoneType.Hand);
        var life = game.Alice.LifeTotal;
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "{W}");
        Assert.True(await game.CastAsync(game.Bob, swords, warlord));
        await game.ResolveAsync();

        // CR 608.2h: seven, itself counted, as it last existed.
        Assert.Equal(life + 7, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ACopyCountsForItsOwnController()
    {
        using var game = Board(2);
        var squadron = (Creature)game.Place(game.Alice, "Battle Squadron");
        game.Script(game.Bob).QueueFromPile(squadron);
        var copy = (Creature)await game.EnterAsync(game.Bob, "Clone");

        // CR 707.2: Bob's four creatures and the copy; Alice still counts only hers.
        Assert.Equal((5, 5), Size(copy));
        Assert.Equal((8, 8), Size(squadron));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AForkAndItsForkCountTheirOwnBoards(int seats, bool graveyard)
    {
        using var game = Board(seats);
        var name = graveyard ? "Nighthawk Scavenger" : "Keldon Warlord";
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, graveyard ? "{1}{B}{B}" : "{2}{R}{R}");
        Assert.True(await game.CastAsync(game.Alice, card));

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        var counted = graveyard ? game.Bob.Zones.Graveyard.CardsView.Single(c => c.Name == "Pacifism")
            : game.Alice.Zones.Battlefield.CardsView.First(c => c.Name == "Grizzly Bears");
        fork.Game.Services.Zones.MoveCard(fork.State.CardMap[counted.InstanceId], counted.Zone, ZoneType.Exile);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        var originalSize = graveyard ? (4, 3) : (7, 7);
        Assert.Equal(graveyard ? (3, 3) : (6, 6), Size((Creature)fork.State.CardMap[card.InstanceId]));
        Assert.Equal(originalSize, Size((Creature)nested.State.CardMap[card.InstanceId]));
        await game.ResolveAsync();
        Assert.Equal(originalSize, Size(card));
    }

    [Fact]
    public void APlayerWhoHasLeftIsNotCounted()
    {
        using var game = Board(4);
        var carol = game.Game.PlayersAsSetUp[2];
        game.Place(carol, "Llanowar Elves");
        game.Place(carol, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(carol, "Forest", ZoneType.Graveyard);
        var elf = (Creature)game.Place(game.Alice, "Heedless One");
        var terravore = (Creature)game.Place(game.Alice, "Terravore");
        Assert.Equal((4, 4), Size(elf));
        Assert.Equal((2, 2), Size(terravore));

        // CR 800.4a: their permanents and their graveyard leave with them.
        game.Game.Leave(carol, LeaveReason.Conceded);

        Assert.Equal((3, 3), Size(elf));
        Assert.Equal((1, 1), Size(terravore));
    }

    [Theory]
    [InlineData("Keldon Warlord", "Mountain", 2, 2)]
    [InlineData("Nighthawk Scavenger", "Swamp", 4, 3)]
    public async Task ASavedCastReplaysToTheSameSize(string name, string land, int power, int toughness)
    {
        var table = Position();
        using var live = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, name);
        GameSnapshot? announced = null;
        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is null) return null;
            if (card.Zone == ZoneType.Stack) announced ??= live.SaveSnapshot();
            return card.Zone == ZoneType.Hand ? LiveTable.Cast(card) : null;
        });
        Assert.Empty(table.Problems);
        Assert.Equal((power, toughness), Size((Creature)card));

        var prompts = Channel.CreateUnbounded<PromptDto>();
        var input = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(announced)))!;
        using var replay = await GameFacade.FromSnapshot(input, () => Position().Facade,
            host => host.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var prompt = await Next();
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        while (!replay.LiveStack.IsEmpty)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next();
        }

        var again = Assert.Single(replay.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), c => c.Name == name);
        Assert.Equal((power, toughness), Size(again));

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [name], Battlefield: [land, land, land, land, "Grizzly Bears"]),
                new Seat(Graveyard: ["Llanowar Elves", "Shock", "Pacifism"]));
            table.KeepOpeningHands = true;
            return table;
        }
    }

    private static TestGame Board(int seats)
    {
        var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        foreach (var name in new[]
        {
            "Forest", "Snow-Covered Swamp", "Stomping Ground", "Ornithopter", "Sol Ring", "Grizzly Bears",
            "Llanowar Elves", "Goblin Guide", "Wall of Omens", "Typhoid Rats", "Phantasmal Bear",
        })
            game.Place(game.Alice, name);
        foreach (var name in new[] { "Forest", "Llanowar Elves", "Typhoid Rats", "Goblin Guide", "Ornithopter" })
            game.Place(game.Bob, name);
        foreach (var name in new[] { "Grizzly Bears", "Forest", "Shock", "Pacifism" })
            game.Place(game.Alice, name, ZoneType.Graveyard);
        foreach (var name in new[] { "Llanowar Elves", "Shock", "Pacifism" })
            game.Place(game.Bob, name, ZoneType.Graveyard);
        foreach (var name in new[] { "Island", "Island", "Island" })
            game.Place(game.Alice, name, ZoneType.Hand);
        return game;
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static (int Power, int Toughness) Size(Creature creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());
}
