using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6517 step 2 — the boundaries of a land search from a spell: a spell with targets beside the search (CR 608.2b),
/// who sees what at three seats (CR 401.2, 701.20a, 701.23a), the searcher leaving at the question (CR 800.4a) and a save
/// made inside the resolution.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class LandSearchSpellBoundaryTests
{
    // CR 608.2b — with every target illegal the spell does not resolve, so it searches and shuffles nothing; with one
    // still legal it resolves and does the rest, the search included.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task ASpellWithTargetsBesideTheSearch_SearchesUnlessEveryTargetIsIllegal(int gone, bool searches)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]), new TestSeat(Deck: ["Forest"]));
        var definition = CardDefinition.Sorcery("Destroy Then Search Fixture", "{0}").Spell(
            targets =>
            {
                targets.Target(TargetSpec.CreaturePermanent);
                targets.Target(TargetSpec.CreaturePermanent);
            },
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.Destroy(new Affected.Target(0)),
                new EffectDef.Destroy(new Affected.Target(1)),
                new EffectDef.SearchForLands(ObjectFilter.Is(CardType.Land), FoundLandsGo.OntoTheBattlefield)))).Build();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var bears = new[] { game.Place(game.Bob, "Grizzly Bears"), game.Place(game.Bob, "Grizzly Bears") };
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());

        (await game.CastAsync(game.Alice, spell, bears[0], bears[1])).Should().BeTrue();
        foreach (var bear in bears.Take(gone)) ScenarioKit.Leave(game, bear, ZoneType.Exile);
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().HaveCount(searches ? 1 : 0);
        shuffled.Should().HaveCount(searches ? 1 : 0);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(searches ? 0 : 1);
    }

    // Only the searcher is shown the library; what goes into the hand is revealed by name, and finding nothing
    // reveals nothing and says nothing about what the library held.
    [Theory]
    [InlineData("Lay of the Land", true)]
    [InlineData("Lay of the Land", false)]
    [InlineData("Farseek", true)]
    [InlineData("Farseek", false)]
    public async Task AtThreeSeats_OnlyTheSearcherSeesTheLibrary(string name, bool finds)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Forest", "Forest"], Library: Enumerable.Repeat(finds ? "Plains" : "Grizzly Bears", 12).ToArray(),
                Wastes: 0),
            new Seat(), new Seat());
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, name);
        var views = new List<PromptDto>();
        table.Observe = p =>
        {
            if (p.LibraryView is not null || p.Candidates is { Count: > 0 } && live.LiveStack.CurrentlyResolving is not null)
                views.Add(p);
        };
        var revealed = new List<CardRevealedEvent>();
        var shuffled = new List<LibraryShuffledEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(revealed.Add);
        live.EventBus.Subscribe<LibraryShuffledEvent>(shuffled.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        views.Should().NotBeEmpty().And.OnlyContain(p => p.PlayerId == table.Alice.Id);
        // Beside the shuffles that started the game, one: the search's.
        shuffled.Where(e => e.Reason.StartsWith("search:", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Player.Should().BeSameAs(table.Alice);
        revealed.Select(e => e.Card.Name).Should().Equal(finds && name == "Lay of the Land" ? ["Plains"] : []);
    }

    // CR 800.4a — the searcher leaves while being asked: nothing is found or moved and the other two play on.
    [Fact]
    public async Task TheSearcherConcedingAtTheSearch_EndsIt()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Farseek"], Battlefield: ["Forest", "Forest"], Library: ["Plains", "Plains"]),
            new Seat(), new Seat());
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Farseek");
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (concession is not null || live.LiveStack.CurrentlyResolving is null) return;
            retired = p;
            concession = live.ConcedeAsync(table.Alice.Id);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        table.Alice.HasLost.Should().BeTrue();
        table.Alice.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name == "Plains");
        live.LiveStack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ASaveMadeAtTheSearchResumesToTheSameGame()
    {
        const int seed = 6517;
        LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Farseek"], Battlefield: ["Forest", "Forest"], Library: ["Plains", "Island", "Swamp", "Mountain"]),
            new Seat());
        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Farseek");
        GameSnapshot? saved = null;
        PromptDto? savedPrompt = null;
        string? atSave = null, resolved = null;
        table.Observe = p =>
        {
            if (saved is null && live.LiveStack.CurrentlyResolving is not null)
            {
                savedPrompt = p;
                atSave = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) resolved ??= Print(live);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        savedPrompt.Should().NotBeNull();
        resolved.Should().NotBeNull().And.NotBe(atSave);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Print(restored).Should().Be(atSave);

        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        prompt.ExpectedKinds.Should().Equal(savedPrompt!.ExpectedKinds);
        prompt.Candidates!.Select(c => c.InstanceId).Should().Equal(savedPrompt.Candidates!.Select(c => c.InstanceId));
        // The live table took the first card offered.
        GameCommand answer = new ChooseLibraryPickCommand(prompt.Candidates![0].InstanceId);
        await restored.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        while (!(await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound))
               .ExpectedKinds.Contains(nameof(PassPriorityCommand))) { }
        Print(restored).Should().Be(resolved);
    }
}
