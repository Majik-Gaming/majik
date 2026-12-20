using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class DragonstormEntryInAGameTests
{
    internal const string Encroaching = "Encroaching Dragonstorm";
    private const string Breaching = "Breaching Dragonstorm";
    private const string Roiling = "Roiling Dragonstorm";
    private const string Dragon = "Universal Automaton";
    private const string Search = EntryBasicLandSearchPartition.Name;
    private const string Return = DragonEntryReturnPartition.Name;
    private const string Family = "line." + TriggeredLineFamily.FamilyName;

    [Theory]
    [InlineData("When a Dragon enters, you may draw a card.", false)]
    [InlineData("When another nontoken creature you control enters, you may draw a card.", false)]
    [InlineData("When a creature you control with power 4 or greater enters, you may draw a card.", false)]
    [InlineData("Whenever a Dragon enters, you may draw a card.", true)]
    public async Task OnlyProvedOptionalEntryWordingReachesTheProofGame(string text, bool supported)
    {
        var card = new CardEntity
        {
            Name = "Optional Entry Fixture", TypeLine = "Enchantment", Layout = "normal", ManaCost = "{2}{G}", OracleText = text,
        };
        var family = new TriggeredLineFamily();
        var reading = family.Read(card, text);
        if (reading is not null) await ProofRunner.For(new TriggeredLineProof()).Baseline(reading);
        Assert.Equal(supported, reading is not null);
    }

    [Theory]
    [InlineData(Search)]
    [InlineData(Return)]
    public async Task EachPartitionRejectsItsChangedWords(string partition)
    {
        var proof = new TriggeredLineProof();
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        var reading = Assert.Single(family.LinesOf(Encroaching), line => proof.PartitionOf(line.Reading) == partition).Reading;
        var runner = ProofRunner.For(proof);
        var mutants = runner.Mutations(reading).Cast<LineReading>().ToArray();
        mutants.Should().OnlyHaveUniqueItems().And.NotContain(reading);
        var changed = mutants.Where(mutant => mutant.Family == reading.Family && mutant.Self == reading.Self
            && mutant.Rest == reading.Rest && proof.PartitionOf(mutant) == partition).ToArray();
        changed.Should().HaveCount(partition == Search ? 6 : 7);
        foreach (var mutant in changed)
            (await runner.Kills(reading, mutant)).Should().BeTrue(mutant.Parameters);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ChoosingZeroOneOrTwoBasicsAlwaysShufflesOnce(int count)
    {
        using var game = new TestGame();
        await VerifySearch(game, game.Alice, count, () => game.EnterAsync(game.Alice, Encroaching));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltCardCastsSearchesAndReturnsInPlayersGames(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Encroaching, Breaching, Roiling], repository, seats).Select(card => card.Name)
            .Should().BeEquivalentTo([Breaching, Roiling]);
        DefinitionGenerator.Generate(repository.GetByName(Breaching)!).Card.Should().BeNull();
        CardRecords.All.Should().NotContainKey(Breaching);
        CardRecords.All[Roiling].Lines.Single(line => line.Line == 2).IsProved.Should().BeFalse();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var player = game.Players[^1];
        game.SetTurn(player);
        var source = (Permanent)game.Place(player, Encroaching, ZoneType.Hand);
        source.Abilities.OfType<TriggeredAbility>().Should().HaveCount(2);
        await VerifySearch(game, player, 2, async () =>
        {
            game.AddMana(player, "3G");
            (await game.CastAsync(player, source)).Should().BeTrue();
        });
        source.Zone.Should().Be(ZoneType.Battlefield);
        await VerifyReturn(game, player, source);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Search)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Return)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Search)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Return)]
    public async Task AThirdSeatControllerSearchesTheirLibraryAndReturnsTheSourceToItsOwner()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Encroaching, ZoneType.Hand);
        await VerifySearch(game, game.Carol, 2, () => game.Services.Zones.MoveCardAsync(source, ZoneType.Hand,
            ZoneType.Battlefield, Context(game, game.Carol), game.Carol).AsTask());
        source.Owner.Should().BeSameAs(game.Alice);
        source.Controller.Should().BeSameAs(game.Carol);
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();

        await game.EnterAsync(game.Bob, Dragon);
        await game.EnterAsync(game.Carol, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0);
        await VerifyReturn(game, game.Carol, source);
        game.Carol.Zones.Hand.CardsView.Should().NotContain(source);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Search)]
    public async Task ATokenCopySearchesAndReturnsAsItsOwnObject()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Encroaching);
        Permanent? copy = null;
        await VerifySearch(game, game.Alice, 2, () =>
        {
            copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice));
            return Task.CompletedTask;
        });
        Assert.NotNull(copy);
        copy.IsToken.Should().BeTrue();
        await VerifyReturn(game, game.Alice, copy);
        original.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ACopyWithoutThePrintedAbilityCannotReturnUntilItIsUncovered()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Encroaching);
        var donor = (Permanent)game.Place(game.Bob, "Glorious Anthem");
        var cover = CopyEffects.RegisterCopy(game.Services.Effects, source, donor);
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(0);
        source.Zone.Should().Be(ZoneType.Battlefield);

        game.Services.Effects.Unregister(cover);
        await VerifyReturn(game, game.Alice, source);
    }

    [Fact]
    public async Task AnAlreadyStackedReturnSurvivesCoveringTheSource()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Encroaching);
        var donor = (Permanent)game.Place(game.Bob, "Glorious Anthem");
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).SourceObject.Should().Be(source.Ref);

        CopyEffects.RegisterCopy(game.Services.Effects, source, donor);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.CardsView.Should().Contain(source);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Search)]
    public async Task TheSearchResolvesAfterTheEnchantmentLeaves()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Encroaching, ZoneType.Hand);
        await VerifySearch(game, game.Alice, 2, async () =>
        {
            await game.EnterAsync(game.Alice, source);
            game.Leave(source, ZoneType.Exile);
        });
        source.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Return)]
    public async Task TheOldReturnCannotMoveTheBlinkResult()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Encroaching);
        var old = source.Ref;
        await game.EnterAsync(game.Alice, Dragon);
        Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0))).SourceObject.Should().Be(old);
        game.Leave(source, ZoneType.Exile);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        await game.Services.Zones.MoveCardAsync(source, ZoneType.Exile, ZoneType.Battlefield, Context(game, game.Alice));
        var shuffles = game.Record<LibraryShuffledEvent>();
        await game.ResolveAsync();

        source.Ref.Should().NotBe(old);
        source.Zone.Should().Be(ZoneType.Battlefield);
        shuffles.Should().ContainSingle("the new object's entry searches, but the old return cannot move it");
        game.Alice.Zones.Hand.CardsView.Should().NotContain(source);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Search)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Return)]
    public async Task EachInstructionAwaitsTheReplacementOfItsOwnMove()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var source = (Permanent)game.Place(player, Encroaching, ZoneType.Hand);
        var movedToExile = game.Place(player, "Plains", ZoneType.Library);
        game.Script(player).QueueLibraryPick(cards => cards.Single(card => card == movedToExile));
        game.Script(player).QueueLibraryPick(_ => null);
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == movedToExile && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        await game.EnterAsync(player, source);
        await game.ResolveAsync();
        movedToExile.Zone.Should().Be(ZoneType.Exile);
        shuffles.Should().ContainSingle();

        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == source && move.ToZone == ZoneType.Hand,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        await game.EnterAsync(player, Dragon);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task TwoSimultaneousDragonsCreateTwoFiringsButOnlyOneReturnInBothGames()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Encroaching);
        var original = source.Ref;
        var first = game.Place(game.Alice, Dragon, ZoneType.Hand);
        var second = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        await game.Services.Zones.MoveCardsToAsync([new(first, ZoneType.Battlefield), new(second, ZoneType.Battlefield)],
            Context(game, game.Alice));
        game.Services.Triggers.QueuedSince(0).Cast<TriggeredAbility>().Should().HaveCount(2)
            .And.OnlyContain(trigger => trigger.SourceObject == original && trigger.TargetRequests.Count == 0);

        var fork = SandboxGame.From(game.Players, new GameRandom(8326372), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var copied = fork.State.CardMap[source.InstanceId];
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        copied.Zone.Should().Be(ZoneType.Hand);
        source.Zone.Should().Be(ZoneType.Battlefield);

        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        moves.Should().ContainSingle(move => move.Card == source && move.ToZone == ZoneType.Hand);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    internal static async Task VerifySearch(TestGame game, Player player, int count, Func<Task> enter)
    {
        var basicLands = new[] { game.Place(player, "Forest", ZoneType.Library), game.Place(player, "Wastes", ZoneType.Library) };
        var nonbasic = game.Place(player, "Stomping Ground", ZoneType.Library);
        game.Place(player, "Grizzly Bears", ZoneType.Library);
        var initialCount = player.Zones.Library.Count;
        var moves = game.Record<CardMovedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var script = game.Script(player);
        foreach (var chosen in basicLands.Take(count)) script.QueueLibraryPick(cards => cards.Single(card => card == chosen));
        if (count < 2) script.QueueLibraryPick(_ => null);
        await enter();
        await game.ResolveAsync();

        script.LibraryPicksSeen.Should().HaveCount(Math.Min(count + 1, 2));
        script.LibraryPicksSeen[0].Candidates.Should().Contain(basicLands)
            .And.OnlyContain(card => card is Card && ((Card)card).Supertypes.Contains(CardSupertype.Basic)
                && CurrentTypes.HasType(card, CardType.Land));
        shuffles.Should().ContainSingle().Which.Player.Should().BeSameAs(player);
        player.Zones.Library.Count.Should().Be(initialCount - count);
        nonbasic.Zone.Should().Be(ZoneType.Library);
        basicLands.Take(count).Cast<Permanent>().Should().OnlyContain(land => land.Zone == ZoneType.Battlefield && land.IsTapped);
        basicLands.Skip(count).Should().OnlyContain(land => land.Zone == ZoneType.Library);
        var entries = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield).ToArray();
        entries.Should().HaveCount(count);
        if (count == 2) entries.Select(move => move.Simultaneous).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
    }

    internal static async Task VerifyReturn(TestGame game, Player controller, Permanent source)
    {
        var owner = source.Owner!;
        var returns = 0;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card != source || move.FromZone != ZoneType.Battlefield || move.ToZone != ZoneType.Hand) return;
            owner.Zones.Hand.CardsView.Should().Contain(source);
            returns++;
        });
        await game.EnterAsync(controller, Dragon);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        firing.SourceObject.Should().Be(source.Ref);
        firing.TargetRequests.Should().BeEmpty();
        await game.ResolveAsync();
        returns.Should().Be(1);
        // CR 111.7, 704.5d: the return occurs before a token outside the battlefield ceases to exist.
        if (source.IsToken)
            owner.Zones.Hand.CardsView.Should().NotContain(source);
        else
        {
            owner.Zones.Hand.CardsView.Should().Contain(source);
            source.Zone.Should().Be(ZoneType.Hand);
        }
    }

    private static ResolutionContext Context(TestGame game, Player player) => new(player, null, game.Context(player), []);
}
