using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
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
/// #6431 — the boundaries of a land search from an activated ability: more than one card (CR 701.23, 205.3i), the reveal
/// of a card put into the hand (CR 701.20a), backing out before paying (CR 734.1), a player
/// leaving at the question (CR 800.4a) and a save made inside the resolution.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class LandSearchActivationBoundaryTests
{
    // The later land search steps put these fields on the effect; the rider runs them for every one of them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASearchForTwoThatShareALandType_AsksOneCardAtATime_AndShufflesOnce(bool takeSecond)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Savannah", "Forest", "Plains", "Island", "Underground Sea"]),
            new TestSeat(Deck: ["Forest"]));
        var definition = CardDefinition.Artifact("Two Land Fixture", "{0}").WithAbility(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), Seq<TargetSpec>.Empty,
            new EffectDef.SearchForLands(ObjectFilter.Is(CardType.Land), FoundLandsGo.OntoTheBattlefieldTapped)
            {
                Count = 2, UpTo = true, ShareALandType = true,
            }, TimingDef.AnyTime)).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single(c => c.Name == "Savannah"));
        game.Script(game.Alice).QueueLibraryPick(offered => takeSecond ? offered.Single(c => c.Name == "Forest") : null);

        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        var asked = game.Script(game.Alice).LibraryPicksSeen;
        asked.Should().HaveCount(2);
        asked[1].Candidates.Select(c => c.Name).Should().BeEquivalentTo(["Forest", "Plains"]);
        var found = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p != source).ToList();
        found.Select(p => p.Name).Should().BeEquivalentTo(takeSecond ? new[] { "Savannah", "Forest" } : ["Savannah"]);
        found.Should().OnlyContain(p => p.IsTapped);
        shuffled.Should().ContainSingle();
    }

    // The pool's largest form of this search: a 100-card library, 40 matching cards, up to three, one shuffle.
    [Fact]
    public async Task AHundredCardLibrary_IsFilteredAndShuffledOnce()
    {
        string[] deck = [.. Enumerable.Repeat("Forest", 40), .. Enumerable.Repeat("Grizzly Bears", 60)];
        using var game = new TestGame(new TestSeat(Deck: deck), new TestSeat(Deck: ["Forest"]));
        var definition = CardDefinition.Artifact("Three Land Fixture", "{0}").WithAbility(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), Seq<TargetSpec>.Empty,
            new EffectDef.SearchForLands(ObjectFilter.Is(CardType.Land), FoundLandsGo.OntoTheBattlefield)
            {
                Count = 3, UpTo = true,
            }, TimingDef.AnyTime)).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var shuffled = game.Record<LibraryShuffledEvent>();
        for (var i = 0; i < 3; i++) game.Script(game.Alice).QueueLibraryPick(offered => offered[0]);

        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Select(seen => seen.Candidates.Count).Should().Equal(40, 39, 38);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(97);
        shuffled.Should().ContainSingle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardPutIntoTheHandIsRevealed_AndNothingIsRevealedWhenNoneIsFound(bool finds)
    {
        using var game = new TestGame(new TestSeat(Deck: finds ? ["Forest", "Grizzly Bears"] : ["Grizzly Bears"]),
            new TestSeat(Deck: ["Forest"]), new TestSeat(Deck: ["Forest"]));
        var sextant = (Permanent)game.Place(game.Alice, "Braidwood Sextant");
        var revealed = game.Record<CardRevealedEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.AddMana(game.Alice, "{2}");

        (await game.ActivateAsync(game.Alice, Ability(sextant))).Should().BeTrue();
        await game.ResolveAsync();

        revealed.Select(e => e.Card.Name).Should().Equal(finds ? ["Forest"] : Array.Empty<string>());
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(finds ? ["Forest"] : Array.Empty<string>());
        shuffled.Should().ContainSingle();
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();
        game.Script(game.Carol).LibraryPicksSeen.Should().BeEmpty();
    }

    [Fact]
    public async Task AnActivationThatCannotBePaid_PaysNothingAndSearchesNothing()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]), new TestSeat(Deck: ["Forest"]));
        var bauble = (Permanent)game.Place(game.Alice, "Wayfarer's Bauble");
        game.AddMana(game.Alice, "{1}");

        (await game.ActivateAsync(game.Alice, Ability(bauble))).Should().BeFalse();

        bauble.Zone.Should().Be(ZoneType.Battlefield);
        bauble.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(1);
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
    }

    // Its own {C} cannot pay the {1}: the same ability taps it (CR 602.2b, 601.2g).
    [Fact]
    public async Task UnexploredTerritory_CannotTapForManaAndSearchAtOnce()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]), new TestSeat(Deck: ["Forest"]));
        var land = (Permanent)game.Place(game.Alice, "Unexplored Territory");

        (await game.ActivateAsync(game.Alice, Ability(land))).Should().BeFalse();

        land.Zone.Should().Be(ZoneType.Battlefield);
        land.IsTapped.Should().BeFalse();
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
    }

    [Fact]
    public async Task CancellingAtTheManaPrompt_KeepsTheSource()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Wayfarer's Bauble", "Island", "Island"]), new Seat());
        using var live = table.Facade;
        var bauble = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Wayfarer's Bauble");
        var cancelled = false;
        table.CancelAt = p => cancelled = cancelled || p.ExpectedKinds.Contains(nameof(ChooseManaCommand));

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(bauble.InstanceId, Ability(bauble).Id)));

        table.Problems.Should().BeEmpty();
        cancelled.Should().BeTrue();
        bauble.Zone.Should().Be(ZoneType.Battlefield);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(c => !c.IsTapped);
        live.LiveStack.IsEmpty.Should().BeTrue();
    }

    // CR 800.4a — the searcher leaves while being asked: nothing is found or moved and the other two play on.
    [Fact]
    public async Task TheSearcherConcedingAtTheSearch_EndsIt()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Sakura-Tribe Elder"]), new Seat(), new Seat());
        using var live = table.Facade;
        var elder = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Sakura-Tribe Elder");
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (concession is not null || live.LiveStack.CurrentlyResolving is null) return;
            retired = p;
            concession = live.ConcedeAsync(table.Alice.Id);
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(elder.InstanceId, Ability(elder).Id)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        table.Alice.HasLost.Should().BeTrue();
        live.LiveStack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ASaveMadeAtTheSearchResumesToTheSameGame()
    {
        const int seed = 6431;
        LiveTable Position() => LiveTable.Create(new Seat(Battlefield: ["Fabled Passage", "Island", "Island", "Island"]), new Seat());
        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var passage = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Fabled Passage");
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
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(passage.InstanceId, Ability(passage).Id)));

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

    private static ActivatedAbility Ability(Permanent source) => LandSearchActivationProof.Search(source);
}
