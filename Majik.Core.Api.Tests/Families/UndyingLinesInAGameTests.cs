using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Named cards play their printed death trigger on the definition, text and factory routes.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("Tests the firing identity and entry counter across the definition, text and factory routes.")]
public sealed partial class UndyingLinesInAGameTests
{
    private const string Keyword = "Undying";
    private const string Ghoul = "Butcher Ghoul";
    private static WholeLineFamily Family => FamilyRegistry.Reader<TriggeredKeywordFamily>();
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static TheoryData<string> Cards()
    {
        var cards = new TheoryData<string>();
        foreach (var line in Family.All().Where(line => line.Parameters == Keyword))
            cards.Add(line.Card);
        return cards;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachNamedCardReturnsOnceWithItsCounterAlreadyPresent(string name)
    {
        await PlayNamedCard(name, null);
        await PlayNamedCard(name, new TestSeat());
    }

    private static async Task PlayNamedCard(string name, TestSeat? thirdSeat)
    {
        Table.Count();
        using var game = new TestGame(carol: thirdSeat);
        OtherLines.Answer(game, EmbeddedCardRepository.Shared.GetByName(name)!);
        var bearer = (Permanent)game.Place(game.Alice, name);
        var printed = Family.LinesOf(name).Should().ContainSingle().Which;
        printed.Text.Should().Be(Keyword);
        var installed = bearer.Abilities.OfType<TriggeredAbility>().Where(t => t.KeywordName == Keyword)
            .Should().ContainSingle().Which;
        installed.Source.Should().BeSameAs(bearer);

        var before = bearer.Ref;
        var entries = WatchReturns(game);
        game.Leave(bearer, ZoneType.Graveyard);
        AtPriority(game, () =>
        {
            var firing = Firings(game).Should().ContainSingle().Which;
            firing.RegisteredOriginal.Should().BeSameAs(installed);
            firing.SourceObject.Should().Be(before);
            firing.Controller.Should().Be(game.Alice);
            bearer.Zone.Should().Be(ZoneType.Graveyard);
        });
        await game.ResolveAsync();

        entries.Should().Equal((bearer, 1));
        bearer.Ref.Should().NotBe(before);
        bearer.Zone.Should().Be(ZoneType.Battlefield);
        bearer.Controller.Should().Be(game.Alice);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheNamedGameFailsIfTheInstalledOperationIsRemovedOrUsesTheWrongCounter(bool changeCounter)
    {
        const string test = nameof(EachNamedCardReturnsOnceWithItsCounterAlreadyPresent);
        var method = typeof(UndyingLinesInAGameTests).GetMethod(test)!;
        var mutated = false;
        var failure = ProofCases.Run(method, [Ghoul], watch: null, test, card =>
        {
            if (card is not Permanent { Name: Ghoul } bearer) return;
            var trigger = bearer.Abilities.OfType<TriggeredAbility>().Single(t => t.KeywordName == Keyword);
            bearer.RemoveAbility(trigger);
            if (changeCounter)
                bearer.AddAbility(Majik.Core.Keywords.ReturnOnDeath.Build(bearer, bearer.Owner!, Keyword,
                    CounterType.MinusOneMinusOne, replacements: null));
            mutated = true;
        });

        mutated.Should().BeTrue();
        failure.Should().BeAssignableTo<Xunit.Sdk.XunitException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SecondDeathReturnsOnlyIfTheCounterWasRemoved(bool remove)
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, Ghoul);
        var entries = WatchReturns(game);
        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();
        entries.Should().Equal((bearer, 1));
        if (remove) CountersService.Remove(bearer, CounterType.PlusOnePlusOne);

        game.Leave(bearer, ZoneType.Graveyard);
        AtPriority(game, () => Firings(game).Should().HaveCount(remove ? 1 : 0));
        await game.ResolveAsync();

        entries.Should().HaveCount(remove ? 2 : 1);
        bearer.Zone.Should().Be(remove ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    [Fact]
    public void ReadsEveryStandaloneOccurrenceAndRoundTripsTheExactPrintedLine()
    {
        var occurrences = FamilyCards.PoolLines().SelectMany(row => row.Lines
            .Select(line => (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(row => row.Reading?.Parameters == Keyword).ToList();

        occurrences.Should().HaveCount(22);
        foreach (var (card, line, reading) in occurrences)
        {
            var citation = Family.Cite(reading!);
            citation.Should().Be("family:triggered-keyword(Undying)");
            var uncited = Family.Uncite(citation, card);
            uncited.Should().Be(reading);
            Family.TryRender(uncited!).Should().Be(line.RecordText);
        }
    }

    private static IEnumerable<TriggeredAbility> Firings(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == Keyword);

    private static List<(Permanent Card, int Counters)> WatchReturns(TestGame game)
    {
        var entries = new List<(Permanent, int)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.FromZone == ZoneType.Graveyard && e.ToZone == ZoneType.Battlefield && e.Card is Permanent card)
                entries.Add((card, card.Counters.Count(CounterType.PlusOnePlusOne)));
        });
        return entries;
    }

    private static void AtPriority(TestGame game, Action action) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            action();
            return PriorityAction.Pass;
        });
}
