using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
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
[PlaysFamily(ArtifactEntryDestroyPermanentFamily.FamilyName, ArtifactGraveyardReturnFamily.FamilyName)]
public sealed partial class SpineOfIshSahInAGameTests
{
    private const string Spine = "Spine of Ish Sah";
    private const string Entry = "line." + ArtifactEntryDestroyPermanentFamily.FamilyName;
    private const string Return = "line." + ArtifactGraveyardReturnFamily.FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;
    public static bool Selects(CardEntity card) => card.Name == Spine;

    [Theory]
    [InlineData("target permanent", "target nonland permanent")]
    [InlineData("its owner's hand", "your hand")]
    [InlineData("a graveyard from the battlefield", "exile from the battlefield")]
    public void AChangedTargetDestinationOrEventIsNotReadAsThePrintedAbility(string oldText, string replacement)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Spine)!;
        var printed = PrintedLines.Of(card).Single(line => line.RecordText.Contains(oldText, StringComparison.Ordinal));
        WholeLineFamily family = printed.Number == 1
            ? new ArtifactEntryDestroyPermanentFamily()
            : new ArtifactGraveyardReturnFamily();
        family.Read(card, printed).Should().NotBeNull();
        var text = printed.RecordText.Replace(oldText, replacement, StringComparison.Ordinal);
        var edited = new CardEntity { Name = "Artifact Fixture", TypeLine = "Artifact", OracleText = text };
        family.Read(edited, text).Should().BeNull();
    }

    [Theory]
    [InlineData("This permanent has \"{0}\"")]
    [InlineData("Station\n4+ | {0}")]
    public void AGrantedOrConditionalParagraphCannotAuthorizeTheFrame(string wrapper)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Spine)!;
        WholeLineFamily[] families = [new ArtifactEntryDestroyPermanentFamily(), new ArtifactGraveyardReturnFamily()];
        foreach (var family in families)
        {
            var printed = PrintedLines.Of(card).Single(line => family.Read(card, line) is not null);
            var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, wrapper, printed.RecordText);
            var scoped = new CardEntity { Name = "Artifact Fixture", TypeLine = "Artifact", OracleText = text };
            family.Read(scoped, printed.RecordText).Should().BeNull();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Entry, Scenario.Baseline)]
    [ProvesFamily(Return, Scenario.Baseline)]
    public async Task ThePrintedArtifactCanDestroyItselfAndReturnInAStrictGame(int seats)
    {
        CardPlayability.RefusedIn([Spine], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Commanders: ["Lathliss, Dragon Queen"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var source = (Permanent)game.Place(you, Spine, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "7");
        var moves = game.Record<CardMovedEvent>();

        (await game.CastAsync(you, source, source)).Should().BeTrue();
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Hand);
        moves.Where(move => ReferenceEquals(move.Card, source)).Select(move => (move.FromZone, move.ToZone)).Should().Equal(
            (ZoneType.Hand, ZoneType.Stack), (ZoneType.Stack, ZoneType.Battlefield),
            (ZoneType.Battlefield, ZoneType.Graveyard), (ZoneType.Graveyard, ZoneType.Hand));
    }

    [Fact]
    [ProvesFamily(Entry, Scenario.ControlChange)]
    [ProvesFamily(Entry, Scenario.ThreeSeats)]
    [ProvesFamily(Entry, Scenario.LastKnownInformation)]
    [ProvesFamily(Return, Scenario.ControlChange)]
    [ProvesFamily(Return, Scenario.ThreeSeats)]
    public async Task StackedDestructionSurvivesControlChangesAndTheSourceReturnsOnlyToItsOwner()
    {
        using var game = new TestGame(carol: new());
        var target = (Permanent)game.Place(game.Bob, "Forest");
        var source = (Permanent)game.Enter(game.Alice, Spine);
        game.Script(game.Alice).QueueTargets([target]);
        (await StackPending(game)).Should().BeTrue();
        var destruction = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        destruction.Controller.Should().BeSameAs(game.Alice);
        destruction.ChosenTargets.Single().Should().Equal(target);

        var departed = source.Ref;
        source.ChangeController(game.Carol);
        target.ChangeController(game.Carol);
        game.Leave(source, ZoneType.Graveyard);
        (await StackPending(game)).Should().BeTrue();
        var returnFiring = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        returnFiring.Controller.Should().BeSameAs(game.Carol);
        returnFiring.SourceObject.Should().Be(departed);
        returnFiring.TargetRequests.Should().BeEmpty();
        destruction.Controller.Should().BeSameAs(game.Alice);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.CardsView.Should().ContainSingle().Which.Should().BeSameAs(source);
        game.Carol.Zones.Hand.CardsView.Should().BeEmpty();
        game.Bob.Zones.Graveyard.CardsView.Should().Contain(target);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewTargetIncarnationOrIndestructiblePermanentSurvives(bool indestructible)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, indestructible ? "Darksteel Citadel" : "Forest");
        game.Enter(game.Alice, Spine);
        game.Script(game.Alice).QueueTargets([target]);
        (await StackPending(game)).Should().BeTrue();

        var oldTarget = target.Ref;
        if (!indestructible)
        {
            game.Leave(target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, controller: game.Bob);
            target.Ref.Should().NotBe(oldTarget);
        }
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(Entry, Scenario.Replacement)]
    [ProvesFamily(Return, Scenario.Replacement)]
    public async Task GraveyardRedirectionPreventsTheReturnTrigger()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var announced = game.Record<StackObjectAddedEvent>();
        var source = (Permanent)game.Enter(game.Alice, Spine);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == source && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Script(game.Alice).QueueTargets([source]);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Exile);
        moves.Should().ContainSingle(move => move.Card == source && move.FromZone == ZoneType.Battlefield)
            .Which.ToZone.Should().Be(ZoneType.Exile);
        moves.Should().NotContain(move => move.Card == source && move.ToZone == ZoneType.Hand);
        announced.Select(item => item.StackObject).OfType<TriggeredAbility>()
            .Should().ContainSingle().Which.TargetRequests.Should().ContainSingle();
    }

    [Fact]
    [ProvesFamily(Return, Scenario.LastKnownInformation)]
    public async Task AnOlderFiringCannotReturnTheCardAfterItLeftAndReenteredTheGraveyard()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Spine);
        var departed = source.Ref;
        game.Leave(source, ZoneType.Graveyard);
        (await StackPending(game)).Should().BeTrue();
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).SourceObject.Should().Be(departed);
        game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Graveyard);
        await game.ResolveAsync();

        source.Ref.Incarnation.Should().Be(departed.Incarnation + 3);
        source.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.CardsView.Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(Entry, Scenario.Copy)]
    [ProvesFamily(Return, Scenario.Copy)]
    public async Task ATokenCopyDestroysAChosenPermanentAndCeasesBeforeItsReturnResolves()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Spine);
        var target = game.Place(game.Bob, "Forest");
        game.Script(game.Alice).QueueTargets([target]);
        var token = Assert.Single(TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Graveyard);

        var departed = token.Ref;
        var resolved = game.Record<StackObjectResolvedEvent>();
        game.Leave(token, ZoneType.Graveyard);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        firing.SourceObject.Should().Be(departed);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.CardsView.Should().BeEmpty();
        game.Alice.Zones.Graveyard.CardsView.Should().BeEmpty();
        resolved.Select(item => item.StackObject).OfType<TriggeredAbility>()
            .Should().ContainSingle().Which.SourceObject.Should().Be(departed);
        original.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheForkKeepsTheDepartedIncarnationOfThePendingOrStackedReturn(bool stacked)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Spine);
        source.ChangeController(game.Carol);
        var departed = source.Ref;
        game.Leave(source, ZoneType.Graveyard);
        if (stacked) (await StackPending(game)).Should().BeTrue();
        var fork = SandboxGame.From(game.Players, new GameRandom(12), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var firing = Assert.IsType<TriggeredAbility>(stacked ? fork.Game.Services.Stack.Top
            : Assert.Single(fork.Game.Services.Triggers.QueuedSince(0)));
        firing.SourceObject.Should().Be(departed);
        firing.Controller.Id.Should().Be(game.Carol.Id);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        fork.State.CardMap[source.InstanceId].Zone.Should().Be(ZoneType.Hand);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static Task<bool> StackPending(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)),
        game.Context());
}
