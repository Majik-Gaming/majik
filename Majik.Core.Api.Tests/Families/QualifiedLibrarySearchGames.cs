using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class QualifiedLibrarySearchGames
{
    [Theory]
    [InlineData("Borderland Ranger", 2, true, true, true)]
    [InlineData("Borderland Ranger", 4, true, true, true)]
    [InlineData("Borderland Ranger", 4, true, true, false)]
    [InlineData("Borderland Ranger", 4, false, true, false)]
    [InlineData("Borderland Ranger", 4, true, false, false)]
    [InlineData("Civic Wayfinder", 2, true, true, true)]
    [InlineData("Civic Wayfinder", 4, true, true, true)]
    [InlineData("Civic Wayfinder", 4, true, false, false)]
    public async Task OptionalBasicSearchAsksBeforeOpeningTheLibrary(string name, int seats, bool accepts, bool hasBasics, bool finds)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.GenerateReplacing(row, typeof(QualifiedLibrarySearchGames));
        result.Refusals.Should().BeEmpty();
        var seat = new TestSeat(Deck: ["Grizzly Bears"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, playersGame: true);
        var forest = game.Place(game.Alice, "Forest", hasBasics ? ZoneType.Library : ZoneType.Graveyard);
        var plains = game.Place(game.Alice, "Plains", hasBasics ? ZoneType.Library : ZoneType.Graveyard);
        game.Place(game.Alice, "Temple Garden", ZoneType.Library);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var events = new List<string>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            e.Card.Should().BeSameAs(plains);
            e.Viewers.Should().BeNull();
            e.From.Should().Be(ZoneType.Library);
            e.Card.Zone.Should().Be(ZoneType.Library);
            events.Add("reveal");
        });
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ =>
        {
            plains.Zone.Should().Be(finds ? ZoneType.Hand : hasBasics ? ZoneType.Library : ZoneType.Graveyard);
            events.Add("shuffle");
        });
        game.Script(game.Alice).QueueYesNo(accepts);
        game.Script(game.Alice).QueueLibraryPick(legal =>
        {
            legal.Should().BeEquivalentTo(hasBasics ? new[] { forest, plains } : []);
            return finds ? plains : null;
        });

        var ranger = (Permanent)DefinitionBuild.Build(result.Card!.Definition, game.Alice);
        await game.EnterAsync(game.Alice, ranger);
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        game.Script(game.Alice).LibraryPicksSeen.Should().HaveCount(accepts ? 1 : 0);
        foreach (var other in game.Players.Where(other => other != game.Alice))
            game.Script(other).LibraryPicksSeen.Should().BeEmpty();
        events.Should().Equal(finds ? ["reveal", "shuffle"] : accepts ? ["shuffle"] : Array.Empty<string>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task IgniteTheBeaconMayFindUpToTwoDistinctPlaneswalkers(int count)
    {
        var seat = new TestSeat(Deck: ["Grizzly Bears"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var first = game.Place(game.Alice, "Jace Beleren", ZoneType.Library);
        var second = game.Place(game.Alice, "Liliana of the Veil", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered =>
        {
            offered.Should().BeEquivalentTo(new[] { first, second });
            return count > 0 ? first : null;
        });
        if (count > 0) game.Script(game.Alice).QueueLibraryPick(offered =>
        {
            offered.Should().ContainSingle().Which.Should().BeSameAs(second);
            return count == 2 ? second : null;
        });

        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Ignite the Beacon", "CCCCW");
        await game.ResolveAsync();

        reveals.Select(reveal => reveal.Card).Should().Equal(new[] { first, second }.Take(count));
        reveals.Should().OnlyContain(reveal => reveal.From == ZoneType.Library && reveal.Viewers == null);
        shuffles.Should().ContainSingle();
        first.Zone.Should().Be(count > 0 ? ZoneType.Hand : ZoneType.Library);
        second.Zone.Should().Be(count > 1 ? ZoneType.Hand : ZoneType.Library);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = SearchInstructionRow.Name)]
    public async Task PlanarBridgeShufflesAfterTheMoveEvenWhenTheMoveIsReplaced(bool replace)
    {
        var seat = new TestSeat(Deck: ["Shock"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var bridge = (Permanent)game.Place(game.Alice, "Planar Bridge");
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var destination = replace ? ZoneType.Exile : ZoneType.Battlefield;
        if (replace)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == creature && move.ToZone == ZoneType.Battlefield,
                (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => creature.Zone.Should().Be(destination));
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "CCCCCCCC");
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single());
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(bridge.Abilities.OfType<ActivatedAbility>())));
        Assert.True(bridge.IsTapped);
        await game.ResolveAsync();
        creature.Zone.Should().Be(destination);
        shuffles.Should().ContainSingle();
    }

    [Fact]
    public async Task ASagaFoundByPlanarBridgeAsksForItsChapter()
    {
        const string saga = "The Elder Dragon War";
        var library = Enumerable.Repeat(saga, 12).ToArray();
        var battlefield = new[] { "Planar Bridge" }.Concat(Enumerable.Repeat("Wastes", 8)).ToArray();
        var table = LiveTable.Create(new Seat(Battlefield: battlefield, Library: library, Wastes: 0), new Seat());
        using var facade = table.Facade;
        var bridge = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Planar Bridge");
        var search = Assert.Single(bridge.Abilities.OfType<ActivatedAbility>());
        table.LibraryPickAnswer = prompt =>
            new ChooseLibraryPickCommand(prompt.Candidates!.First(card => card.Name == saga).InstanceId);
        table.ModeAnswer = 1;

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(bridge.InstanceId, search.Id)));

        table.Problems.Should().BeEmpty();
        var found = (Permanent)table.In(table.Alice, ZoneType.Battlefield, saga);
        found.SagaState!.LoreCounters.Should().Be(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task ASingleSearchExaminesEachCandidateOnlyOnce(int librarySize)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", librarySize)]);
        using var game = new TestGame(seat, new TestSeat());
        var you = game.Alice;
        var visits = 0;
        var search = new LandSearchRider(_ =>
        {
            visits++;
            return true;
        }, "Island card") { Optional = false, Count = 2, UpTo = true, IntoHand = true };
        var shuffles = game.Record<LibraryShuffledEvent>();
        var found = await search.SearchAsync(new ResolutionContext(you, game.Script(you), game.Context(you), []),
            you, "counted search fixture");

        visits.Should().Be(librarySize);
        found.Should().HaveCount(Math.Min(2, librarySize)).And.OnlyHaveUniqueItems();
        shuffles.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Search your library for a creature card, reveal it, put it into your hand, then shuffle and draw a card.")]
    [InlineData("Search your library for a creature card, reveal it, shuffle, then put it into your hand.")]
    [InlineData("Search your library for a creature card, put it into your hand, then shuffle.")]
    [InlineData("Search your library for an instant card, put it onto the battlefield, then shuffle.")]
    [InlineData("Search your library for up to three artifact cards, reveal them, put them into your hand, then shuffle.")]
    public void SimilarSpellsHaveNoSearchInstructionClaim(string text)
    {
        var row = new CardEntity { Name = "Search fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = text };
        Assert.Null(new InstructionSpellFamily().Read(row, text));
    }
}
