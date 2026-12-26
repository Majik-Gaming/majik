using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(EntryOrAttackLibraryDragonFamily.FamilyName)]
public sealed partial class UreniOfTheUnwrittenInAGameTests
{
    private const string Ureni = "Ureni of the Unwritten";
    private const string Terror = "Terror of Mount Velus";
    private const string Changeling = "Universal Automaton";
    private const string HighDragon = "The Ur-Dragon";
    private const string Family = "line." + EntryOrAttackLibraryDragonFamily.FamilyName;
    private const int OrderSeed = 349155097;

    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;
    public static bool Selects(CardEntity card) => card.Name == Ureni;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task ARealCastLooksPrivatelyAndOffersOnlyCreaturesWithTheSubtypeInTheFirstEight(int seats)
    {
        CardPlayability.RefusedIn([Ureni], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Commanders: ["Eshki, Temur's Roar"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, Ureni, ZoneType.Hand);
        var cards = Library(game, you, "Nameless Inversion", "Forest", Changeling, "Grizzly Bears", Terror,
            "Lightning Bolt", HighDragon, "Island", "Lathliss, Dragon Queen", "Mountain");
        CurrentCharacteristics.HasSubtype(cards[0], CardSubtype.Dragon).Should().BeTrue();
        CurrentCharacteristics.HasType(cards[0], CardType.Creature).Should().BeFalse();
        SpellManaValue.Of(cards[6]).Should().BeGreaterThan(8);
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var moves = game.Record<CardMovedEvent>();
        var script = game.Script(you);
        script.QueueLibraryPick(options =>
        {
            options.Should().Equal(cards[2], cards[4], cards[6]);
            foreach (var card in cards.Take(8))
            {
                SeatCardView.Of(you, card).MayKnowFace.Should().BeTrue();
                foreach (var foe in game.Players.Where(player => player != you))
                    SeatCardView.Of(foe, card).MayKnowFace.Should().BeFalse();
            }
            SeatCardView.Of(you, cards[8]).MayKnowFace.Should().BeFalse();
            return cards[4];
        });

        game.AddMana(you, "4GUR");
        (await game.CastAsync(you, source)).Should().BeTrue();
        GameRandomRegistry.Set(you, new GameRandom(OrderSeed));
        await game.ResolveAsync();

        source.HasEffectiveKeyword("Flying").Should().BeTrue();
        source.HasEffectiveKeyword("Trample").Should().BeTrue();
        // The selected creature's own entry trigger resolves through normal priority.
        source.HasEffectiveKeyword("Double Strike").Should().BeTrue();
        casts.Should().ContainSingle().Which.Spell.Card.Should().BeSameAs(source);
        reveals.Should().BeEmpty();
        moves.Should().ContainSingle(move => move.FromZone == ZoneType.Library)
            .Which.ArrivedCard.Should().BeSameAs(cards[4]);
        cards[4].Zone.Should().Be(ZoneType.Battlefield);
        SeatCardView.Of(game.Alice, cards[4]).MayKnowFace.Should().BeTrue();
        var remainder = cards.Take(8).Where(card => card != cards[4]).ToList();
        var expected = cards.Skip(8).Concat(Shuffled(remainder, OrderSeed)).ToArray();
        you.Zones.Library.CardsView.Should().Equal(expected);
        expected.Should().OnlyContain(card => !SeatCardView.Of(you, card).MayKnowFace);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ShortAndEmptyLibrariesLookOnlyAtExistingCardsAndAllowDeclining(int count)
    {
        using var game = new TestGame();
        string[] names = ["Forest", "Wastes", Changeling];
        var cards = Library(game, game.Alice, names[..count]);
        var script = game.Script(game.Alice);
        if (count > 0) script.QueueLibraryPick(options =>
        {
            options.Should().HaveCount(count == 3 ? 1 : 0);
            return null;
        });

        game.Enter(game.Alice, Ureni);
        GameRandomRegistry.Set(game.Alice, new GameRandom(OrderSeed));
        await game.ResolveAsync();

        script.LibraryPicksSeen.Should().HaveCount(count == 0 ? 0 : 1);
        game.Alice.Zones.Library.CardsView.Should().Equal(Shuffled(cards.ToList(), OrderSeed));
        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Battlefield.CardsView.Should().ContainSingle();
    }

    [Fact]
    public async Task DeclaringUreniAsAnAttackerOffersNewCardsDuringCombat()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Ureni);
        var cards = Library(game, game.Alice, "Forest", Changeling, "Mountain");
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(source, game.Carol)]));
        script.QueueLibraryPick(options => options.Should().ContainSingle().Which);
        await game.RunTurnAsync(game.Alice, turn: 2);

        script.LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Should().Equal(cards[1]);
        cards[0].Zone.Should().Be(ZoneType.Hand);
        cards[1].Zone.Should().Be(ZoneType.Battlefield);
        cards[2].Zone.Should().Be(ZoneType.Library);
        game.Carol.LifeTotal.Should().Be(13);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange)]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task AStolenUrenisFiringKeepsItsControllerAfterFurtherControlAndZoneChanges()
    {
        using var game = new TestGame(carol: new());
        var owners = Library(game, game.Bob, Changeling);
        var other = Library(game, game.Alice, Changeling);
        var choosers = Library(game, game.Carol, Changeling);
        var source = ControlledNotOwned.Put(game, game.Bob, game.Carol, Ureni);
        game.Script(game.Carol).QueueLibraryPick(options => options.Should().ContainSingle().Which);
        source.ChangeController(game.Alice);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Exile);
        source.Owner.Should().BeSameAs(game.Bob);
        game.Carol.Zones.Battlefield.CardsView.Should().Contain(choosers[0]);
        game.Bob.Zones.Library.CardsView.Should().Equal(owners);
        game.Alice.Zones.Library.CardsView.Should().Equal(other);
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement)]
    public async Task TheChosenCreatureUsesTheAwaitedZoneMoveWithoutASeparateReveal()
    {
        using var game = new TestGame();
        var cards = Library(game, game.Alice, Terror, "Wastes", "Forest");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == cards[0] && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Script(game.Alice).QueueLibraryPick(options => options.Should().ContainSingle().Which);
        var reveals = game.Record<CardRevealedEvent>();
        var source = (Permanent)game.Enter(game.Alice, Ureni);
        GameRandomRegistry.Set(game.Alice, new GameRandom(OrderSeed));
        await game.ResolveAsync();

        cards[0].Zone.Should().Be(ZoneType.Exile);
        source.HasEffectiveKeyword("Double Strike").Should().BeFalse();
        game.Alice.Zones.Library.CardsView.Should().Equal(Shuffled(cards[1..].ToList(), OrderSeed));
        reveals.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Grafdigger's Cage", false, ZoneType.Library)]
    [InlineData("Grafdigger's Cage", true, ZoneType.Library)]
    [InlineData("Containment Priest", false, ZoneType.Exile)]
    public async Task TheBottomGroupIncludesAProhibitedEntryAndExcludesARedirectedOne(
        string replacement, bool entersDuringChoice, ZoneType destination)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var cards = Library(game, you, [.. Enumerable.Repeat("Forest", 7), Changeling, "Island", "Mountain"]);
        var dragon = cards[7];
        if (!entersDuringChoice) game.Enter(game.Bob, replacement);
        game.Script(you).QueueLibraryPick(options =>
        {
            cards.Take(8).Should().OnlyContain(card => SeatCardView.Of(you, card).MayKnowFace);
            cards.Should().OnlyContain(card => !SeatCardView.Of(game.Bob, card).MayKnowFace);
            if (!entersDuringChoice && destination == ZoneType.Library)
            {
                options.Should().BeEmpty();
                return null;
            }

            options.Should().ContainSingle().Which.Should().BeSameAs(dragon);
            if (entersDuringChoice) game.Enter(game.Bob, replacement);
            return dragon;
        });

        var source = game.Place(you, Ureni, ZoneType.Hand);
        game.AddMana(you, "4GUR");
        (await game.CastAsync(you, source)).Should().BeTrue();
        GameRandomRegistry.Set(you, new GameRandom(OrderSeed));
        await game.ResolveAsync();

        dragon.Zone.Should().Be(destination);
        var bottom = cards.Take(destination == ZoneType.Library ? 8 : 7).ToList();
        you.Zones.Library.CardsView.Should().Equal(cards.Skip(8).Concat(Shuffled(bottom, OrderSeed)));
    }

    [Fact]
    public async Task ObjectsThatLeftTheLibraryWhileTheChoiceWasOpenAreNoLongerLookedAtObjects()
    {
        using var game = new TestGame();
        var cards = Library(game, game.Alice, Changeling, "Wastes", "Forest");
        var refs = cards.Take(2).Select(card => card.Ref).ToArray();
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            var selected = options.Should().ContainSingle().Which;
            foreach (var moved in cards.Take(2))
            {
                game.Services.Zones.MoveCard(moved, ZoneType.Library, ZoneType.Exile);
                game.Services.Zones.MoveCard(moved, ZoneType.Exile, ZoneType.Library);
            }
            return selected;
        });
        game.Enter(game.Alice, Ureni);
        await game.ResolveAsync();

        cards.Take(2).Select(card => card.Ref).Should().NotEqual(refs);
        game.Alice.Zones.Library.CardsView.Should().Equal(cards);
        game.Alice.Zones.Battlefield.CardsView.Should().ContainSingle();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task ACopysEntryUsesItsOwnControllerAndLeavesTheOriginalAlone()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Ureni);
        var ours = Library(game, game.Alice, Changeling);
        var theirs = Library(game, game.Bob, Terror);
        game.Script(game.Alice).QueueLibraryPick(options => options.Should().ContainSingle().Which);
        TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones).Should().ContainSingle();
        await game.ResolveAsync();

        ours[0].Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.Zones.Library.CardsView.Should().Equal(theirs);
        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePendingOrStackedFiringCanForkAndBothForksRandomizeTheSameObjects(bool stacked)
    {
        using var live = new TestGame();
        var cards = Library(live, live.Alice, "Forest", Changeling, "Wastes", "Island");
        var ureni = (Permanent)live.Enter(live.Alice, Ureni);
        if (stacked) (await live.Services.Triggers.PutPendingTriggersOnStackAsync(live.Alice,
            live.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)live.Script(seat)), live.Context())).Should().BeTrue();

        var outcomes = new List<Guid[]>();
        for (var repeat = 0; repeat < 2; repeat++)
        {
            var fork = SandboxGame.From(live.Players, new GameRandom(OrderSeed), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueLibraryPick(options => options.Should().ContainSingle().Which);
                return script;
            }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
            fork.State.IsComplete.Should().BeTrue();
            var firing = Assert.IsType<TriggeredAbility>(stacked ? fork.Game.Services.Stack.Top
                : Assert.Single(fork.Game.Services.Triggers.QueuedSince(0)));
            firing.SourceObject.Should().Be(ureni.Ref);
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            fork.State.CardMap[cards[1].InstanceId].Zone.Should().Be(ZoneType.Battlefield);
            outcomes.Add(fork.Game.Players[0].Zones.Library.CardsView.Select(card => card.InstanceId).ToArray());
        }

        outcomes[0].Should().Equal(outcomes[1]);
        outcomes[0].Should().Equal(Shuffled(cards.Where(card => card != cards[1]).ToList(), OrderSeed)
            .Select(card => card.InstanceId));
        live.Alice.Zones.Library.CardsView.Should().Equal(cards);
    }

    private static Card[] Library(TestGame game, Player player, params string[] names) =>
        [.. names.Select(name => game.Place(player, name, ZoneType.Library))];

    [Theory]
    [InlineData("Whenever Ureni enters or attacks", "Whenever another Dragon enters or attacks")]
    [InlineData("top eight", "top seven")]
    [InlineData("Dragon creature card", "creature card")]
    [InlineData("look at", "reveal")]
    [InlineData("in a random order", "in any order")]
    public void ChangedInstructionsCannotClaimThePrintedProof(string original, string replacement)
    {
        var family = new EntryOrAttackLibraryDragonFamily();
        var u = EmbeddedCardRepository.Shared.GetByName(Ureni)!;
        var line = PrintedLines.Of(u).Single(printed => family.Read(u, printed) is not null);
        var changed = line.RecordText.Replace(original, replacement, StringComparison.Ordinal);
        var host = new CardEntity { Name = Ureni, TypeLine = u.TypeLine, OracleText = changed };
        family.Read(host, changed).Should().BeNull();
    }

    [Theory]
    [InlineData("This creature has \"\n{0}\n\"")]
    [InlineData("Station\n4+ | {0}")]
    public void GrantedOrConditionalTextCannotClaimTheStandingTrigger(string wrapper)
    {
        var family = new EntryOrAttackLibraryDragonFamily();
        var u = EmbeddedCardRepository.Shared.GetByName(Ureni)!;
        var line = PrintedLines.Of(u).Single(printed => family.Read(u, printed) is not null);
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, wrapper, line.RecordText);
        var host = new CardEntity { Name = Ureni, TypeLine = u.TypeLine, OracleText = text };
        family.Read(host, line.RecordText).Should().BeNull();
    }

    private static List<T> Shuffled<T>(List<T> cards, int seed)
    {
        if (cards.Count > 1) new GameRandom(seed).Shuffle(cards);
        return cards;
    }
}
