using System.Collections.Frozen;
using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every claimed Fabricate line plays both choices. Other cards' independent open lines keep them outside the claim.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(FabricateFamily))]
[PlaysFamily("fabricate")]
public sealed partial class FabricateLinesInAGameTests
{
    private const string Keyword = "Fabricate";
    private const string Augmenter = "Visionary Augmenter";
    private const string Edgecrafters = "Elegant Edgecrafters";
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("fabricate");
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayBothChoices);
    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachNamedCardResolvesBothChoices(string name) => PlayBothChoices(name);

    private static async Task PlayBothChoices(string name)
    {
        var value = int.Parse(Family.LinesOf(name).Single().Text.AsSpan("Fabricate ".Length), CultureInfo.InvariantCulture);
        await Play(name, value, counters: true);
        await Play(name, value, counters: false);
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Edgecrafters, Keyword)]
    public Task TextBuild_OffersFabricateAfterPriority() => Play(Edgecrafters, 2, counters: true);

    [Fact]
    public Task FabricateThreeCreatesThreeServos() => Play("Marionette Master", 3, counters: false);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CompletedCardsPassTheDeckGate(int seats)
    {
        var cards = Family.PlayedCards();
        cards.Should().HaveCount(14).And.Contain("Cultivator of Blades");
        CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        CardPlayability.RefusedIn(["Cayth, Famed Mechanist", "Marionette Master"],
            EmbeddedCardRepository.Shared, seats).Should().HaveCount(2);
    }

    [Fact]
    public void ReadsOnlyTheSixteenPrintedKeywordLines_InTheirCanonicalForm()
    {
        var occurrences = FamilyCards.PoolLines().SelectMany(row => row.Lines
            .Select(line => (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(row => row.Reading is not null).ToList();
        occurrences.GroupBy(row => row.Reading!.Parameters).OrderBy(group => group.Key)
            .Select(group => (group.Key, group.Count())).Should().Equal(("1", 10), ("2", 5), ("3", 1));
        foreach (var (card, line, reading) in occurrences)
        {
            var citation = Family.Cite(reading!);
            var uncited = Family.Uncite(citation, card);
            uncited.Should().Be(reading);
            Family.TryRender(uncited!).Should().Be(line.Text);
        }
    }

    [Fact]
    public async Task LeavingBeforeResolutionSkipsTheQuestion()
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        AtPriority(game, () => game.Leave(bearer, ZoneType.Graveyard));
        await game.ResolveAsync();
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        Servos(game.Alice).Should().HaveCount(2);
    }

    [Fact]
    public async Task BlinkKeepsTheOldFiringAndGivesTheNewObjectItsOwnFiring()
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        var first = bearer.Ref;
        game.Script(game.Alice).QueueYesNo(true);
        AtPriority(game, () =>
        {
            game.Leave(bearer, ZoneType.Exile);
            game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        });
        await game.ResolveAsync();
        bearer.Ref.Should().NotBe(first);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        Servos(game.Alice).Should().HaveCount(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangingControlLeavesTheChoiceWithTheTriggersController(bool counters)
    {
        using var game = new TestGame(carol: new TestSeat());
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        AtPriority(game, () => bearer.ChangeController(game.Bob));
        game.Script(game.Alice).QueueYesNo(counters);
        var putBy = new List<Player?>();
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == bearer,
            (intent, _) => { putBy.Add(intent.PutBy); return intent; }, oneShot: true));
        await game.ResolveAsync();

        bearer.Controller.Should().Be(game.Bob);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        game.Script(game.Bob).YesNoAsked.Should().BeEmpty();
        game.Script(game.Carol).YesNoAsked.Should().BeEmpty();
        putBy.Should().Equal(counters ? [game.Alice] : Array.Empty<Player?>());
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters ? 2 : 0);
        Servos(game.Alice).Should().HaveCount(counters ? 0 : 2);
        Servos(game.Bob).Should().BeEmpty();
        Servos(game.Carol).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SolemnitySkipsTheChoice_AnOrdinaryReplacementCanReduceAChosenPlacementToZero(bool prohibited)
    {
        using var game = new TestGame();
        if (prohibited) game.Place(game.Bob, "Solemnity");
        var bearer = (Permanent)game.Enter(game.Alice, Augmenter);
        var placements = game.Record<CounterAddedEvent>();
        var modified = 0;
        if (!prohibited)
        {
            game.Script(game.Alice).QueueYesNo(true);
            game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
                (intent, _) => intent.Target == bearer,
                (intent, _) => { modified++; return intent with { Amount = 0 }; }, oneShot: true));
        }
        await game.ResolveAsync();
        placements.Should().BeEmpty();
        modified.Should().Be(prohibited ? 0 : 1);
        game.Script(game.Alice).YesNoAsked.Should().HaveCount(prohibited ? 0 : 1);
        Servos(game.Alice).Should().HaveCount(prohibited ? 2 : 0);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(32)]
    public async Task ReplacedServosEnterAsOneBatchOfArtifacts(int count)
    {
        using var game = new TestGame();
        var script = game.Script(game.Alice);
        script.QueueYesNo(false);
        script.QueueYesNo(true);
        var creations = 0;
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (_, _) => throw new InvalidOperationException("Token creation must await the choice."),
            async (intent, _, context) =>
            {
                creations++;
                intent.Count.Should().Be(2);
                var bigger = await context.Decisions.MayAsync(intent.Controller, context.Game, "Increase the batch?",
                    BotIntent.Token, null, context.Ct);
                return bigger ? intent with { Count = count } : intent;
            }, oneShot: true));
        var moves = game.Record<CardMovedEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(entry =>
        {
            if (entry.ToZone == ZoneType.Battlefield && entry.Card is Permanent { IsToken: true })
                CurrentCharacteristics.HasType(entry.Card, CardType.Artifact).Should().BeTrue();
        });
        game.Enter(game.Alice, Augmenter);
        await game.ResolveAsync();
        script.YesNoAsked.Should().HaveCount(2);
        creations.Should().Be(1);
        AssertServos(moves, game.Alice, count);
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 5)]
    public async Task ServoReplacementOrderUsesOneChoiceForTheWholeBatch(int first, int count)
    {
        using var game = new TestGame();
        var script = game.Script(game.Alice);
        script.QueueYesNo(false);
        script.QueueReplacementOrder(first);
        var bus = game.Services.Replacements;
        var addOne = new LambdaReplacement<TokenCreationIntent>((_, _) => true,
            (intent, _) => intent with { Count = intent.Count + 1 }, oneShot: true, tag: "Add one");
        var doubleBatch = TokenDoublerReplacement.ForController(game.Alice);
        bus.Register(addOne);
        bus.Register(doubleBatch);
        var moves = game.Record<CardMovedEvent>();
        game.Enter(game.Alice, Augmenter);

        await game.ResolveAsync();

        AssertServos(moves, game.Alice, count);
        bus.Registered<TokenCreationIntent>().Should().NotContain(addOne);
    }

    [Fact]
    public async Task APrintedInstanceCanBelongToANoncreaturePermanent()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Artifact("Noncreature bearer", "{2}").WithKeyword(Keyword, 1);
        var bearer = (Permanent)game.Enter(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        CurrentCharacteristics.HasType(bearer, CardType.Creature).Should().BeFalse();
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        Servos(game.Alice).Should().BeEmpty();
    }

    [Fact]
    public async Task TwoInstancesAreIndependent()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Two instances", "{2}", 2, 2)
            .WithKeyword(Keyword, 2).WithKeyword(Keyword, 1);
        var bearer = (Permanent)game.Enter(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var script = game.Script(game.Alice);
        script.QueueYesNo(true);
        script.QueueYesNo(false);
        await game.ResolveAsync();
        script.YesNoAsked.Should().HaveCount(2);
        var firstValue = script.YesNoAsked[0].Contains("2 +1/+1", StringComparison.Ordinal) ? 2 : 1;
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(firstValue);
        Servos(game.Alice).Should().HaveCount(3 - firstValue);
    }

    private static async Task Play(string name, int value, bool counters)
    {
        using var game = new TestGame();
        var script = game.Script(game.Alice);
        script.QueueYesNo(counters);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        var placements = game.Record<CounterAddedEvent>();
        var moves = game.Record<CardMovedEvent>();
        AtPriority(game, () =>
        {
            game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == Keyword)
                .Should().ContainSingle().Which.KeywordValue.Should().Be(value);
            script.YesNoAsked.Should().BeEmpty();
            placements.Should().BeEmpty();
            Servos(game.Alice).Should().BeEmpty();
        });

        await game.ResolveAsync();

        script.TargetRequestsSeen.Should().BeEmpty();
        script.YesNoAsked.Should().ContainSingle().Which.Should().Contain($"{value} +1/+1")
            .And.Contain($"{value} Servo");
        if (counters)
        {
            var placement = placements.Should().ContainSingle().Which;
            (placement.Target, placement.CounterType, placement.Amount).Should().Be((bearer, CounterType.PlusOnePlusOne, value));
        }
        else placements.Should().BeEmpty();
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters ? value : 0);
        AssertServos(moves, game.Alice, counters ? 0 : value);
    }

    private static void AtPriority(TestGame game, Action action) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            action();
            return PriorityAction.Pass;
        });

    private static IEnumerable<Permanent> Servos(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == "Servo Token");

    private static void AssertServos(IEnumerable<CardMovedEvent> moves, Player controller, int count)
    {
        var entries = moves.Where(e => e.ToZone == ZoneType.Battlefield && e.Card is Permanent { IsToken: true }).ToArray();
        entries.Should().HaveCount(count);
        if (count > 1) entries[0].Simultaneous.Should().NotBeNull();
        foreach (var entry in entries)
        {
            entry.Simultaneous.Should().BeSameAs(entries[0].Simultaneous);
            var token = Assert.IsType<Creature>(entry.Card);
            token.Name.Should().Be("Servo Token");
            token.Owner.Should().Be(controller);
            token.Controller.Should().Be(controller);
            (token.BasePower, token.BaseToughness).Should().Be((1, 1));
            CardColors.GetColors(token).Should().BeEmpty();
            CurrentCharacteristics.HasSubtype(token, CardSubtype.Servo).Should().BeTrue();
            CurrentCharacteristics.HasType(entry.Card, CardType.Artifact).Should().BeTrue();
        }
        entries.Select(e => ((Permanent)e.Card).Ref).Should().OnlyHaveUniqueItems();
        Servos(controller).Should().HaveCount(count);
    }
}
