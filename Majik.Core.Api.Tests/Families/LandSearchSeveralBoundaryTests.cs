using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6517 step 3 — the boundaries of a search for several lands: which printed lines the families read, who sees what at
/// three seats (CR 401.2, 701.20a, 701.23a), the searcher leaving between two picks (CR 800.4a) and a save made there.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class LandSearchSeveralBoundaryTests
{
    private const string Search = "Search your library for ";

    [Theory]
    [InlineData("up to two basic land cards, put them onto the battlefield tapped, then shuffle.")]
    [InlineData("up to two Forest cards, put them onto the battlefield, then shuffle.")]
    [InlineData("two basic land cards, put them onto the battlefield, then shuffle.")]
    [InlineData("up to three basic land cards, reveal them, put them into your hand, then shuffle.")]
    [InlineData("up to two Forest cards, reveal those cards, put them into your hand, then shuffle.")]
    [InlineData("up to two basic land cards that share a land type, put them onto the battlefield tapped, then shuffle.")]
    [InlineData("up to two basic land cards, reveal those cards, put one onto the battlefield tapped and the other into your hand, then shuffle.")]
    public void ASpellLine_IsRead(string rest) => Spell(Search + rest).Should().NotBeNull();

    // Other split destinations, qualities, counts and words that do not agree with the count stay refused.
    [Theory]
    [InlineData("up to two basic land cards, reveal those cards, put one onto the battlefield untapped and the other into your hand, then shuffle.")]
    [InlineData("up to two basic land cards and/or Gate cards, put them onto the battlefield tapped, then shuffle.")]
    [InlineData("up to two basic land cards with different names, put them onto the battlefield tapped, then shuffle.")]
    [InlineData("up to two basic land cards, put it onto the battlefield tapped, then shuffle.")]
    [InlineData("a basic land card, put them onto the battlefield tapped, then shuffle.")]
    [InlineData("up to one basic land card, put it onto the battlefield tapped, then shuffle.")]
    [InlineData("a basic land card that share a land type, put it onto the battlefield tapped, then shuffle.")]
    [InlineData("up to two basic land cards, put them into your hand, then shuffle.")]
    [InlineData("up to two basic land cards, put them onto the battlefield tapped, then shuffle. You gain 7 life.")]
    [InlineData("up to two basic land cards, put them onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.")]
    [InlineData("up to two creature cards, reveal them, put them into your hand, then shuffle.")]
    [InlineData("any number of basic land cards, reveal them, put them into your hand, then shuffle.")]
    public void ANearMiss_IsNotRead(string rest) => Spell(Search + rest).Should().BeNull();

    private static LineReading? Spell(string line) => new LandSearchSpellFamily().Read(
        new CardEntity { Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", ManaCost = "{0}", OracleText = line }, line);

    // Only the searcher is shown the library, at each pick; what goes into the hand is revealed by name once the
    // search is over, and a land for the battlefield is not revealed.
    [Theory]
    [InlineData("Seek the Horizon", true)]
    [InlineData("Explosive Vegetation", false)]
    public async Task AtThreeSeats_OnlyTheSearcherSeesTheLibrary(string name, bool hand)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Forest", "Forest", "Forest", "Forest"],
                Library: Enumerable.Repeat("Plains", 12).ToArray(), Wastes: 0),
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
        views.Should().HaveCountGreaterThanOrEqualTo(2).And.OnlyContain(p => p.PlayerId == table.Alice.Id);
        shuffled.Where(e => e.Reason.StartsWith("search:", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Player.Should().BeSameAs(table.Alice);
        revealed.Select(e => e.Card.Name).Should().Equal(hand ? ["Plains", "Plains", "Plains"] : []);
    }

    // CR 800.4a — the searcher leaves between the two picks: nothing is moved and the other two play on.
    [Fact]
    public async Task TheSearcherConcedingAtTheSecondPick_EndsIt()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Explosive Vegetation"], Battlefield: ["Forest", "Forest", "Forest", "Forest"],
                Library: ["Plains", "Plains", "Plains"]),
            new Seat(), new Seat());
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Explosive Vegetation");
        Task? concession = null;
        PromptDto? retired = null;
        var picks = 0;
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (concession is not null || live.LiveStack.CurrentlyResolving is null || ++picks < 2) return;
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
    public async Task ASaveMadeAtTheSecondPickResumesToTheSameGame()
    {
        const int seed = 6517;
        LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Explosive Vegetation"], Battlefield: ["Forest", "Forest", "Forest", "Forest"],
                Library: ["Plains", "Island", "Swamp", "Mountain"]),
            new Seat());
        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Explosive Vegetation");
        GameSnapshot? saved = null;
        PromptDto? savedPrompt = null;
        string? atSave = null, resolved = null;
        var picks = 0;
        table.Observe = p =>
        {
            if (saved is null && live.LiveStack.CurrentlyResolving is not null && ++picks == 2)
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
