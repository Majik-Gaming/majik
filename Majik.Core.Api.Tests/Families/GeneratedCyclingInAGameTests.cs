using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.29. Games through the generated cycling definitions, alongside the family-wide games.</summary>
[Trait("Category", "Guard")]
public sealed partial class GeneratedCyclingInAGameTests
{
    private const string Mauler = "Barkhide Mauler";
    private const string Hundroog = "Hundroog";

    private static readonly string[] Cohort =
    [
        Mauler, "Blasted Landscape", "Coastal Peak", "Festering Thicket", "Glittering Massif", Hundroog,
        "Keeneye Aven", "Macetail Hystrodon", "Pendrell Drake", "Polluted Mire", "Primoc Escapee",
        "Rain-Slicked Copse", "Sandbar Merfolk", "Sandbar Serpent", "Umbral Expanse",
    ];

    public static IEnumerable<object[]> Cards() => Cohort.Select(name => new object[] { name });

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheNamedCardInAThreeSeatGame_PaysAndDrawsForItsOwner(string name)
    {
        using var game = ThreeSeats();
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var top = game.Alice.Zones.Library.GetCards().First();
        var ability = Cycling(card);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(marker => marker.Keyword == "Cycling");
        var price = name is Hundroog or "Macetail Hystrodon" ? 3 : 2;
        game.AddMana(game.Alice, price.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var discards = game.Record<DiscardedEvent>();
        var cycles = game.Record<CardCycledEvent>();
        var draws = game.Record<CardDrawnEvent>();

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
        discards.Should().ContainSingle().Which.Should().Match<DiscardedEvent>(e =>
            e.WasCost && e.ForCycling && e.Card == card && e.Player == game.Alice);
        cycles.Should().ContainSingle().Which.Should().Match<CardCycledEvent>(e => e.Card == card && e.Player == game.Alice);
        draws.Should().BeEmpty();

        await game.ResolveAsync();
        draws.Should().ContainSingle().Which.Should().Match<CardDrawnEvent>(e => e.Card == top && e.Player == game.Alice);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        game.Carol.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheCohortHasCompleteRecordsAndIsPlayable(int seats)
    {
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        foreach (var name in Cohort)
        {
            CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved);
        }
    }

    [Fact]
    public async Task CounteringCyclingLeavesItsCostPaid_AndTheCycleOrDiscardTriggerFiresOnce()
    {
        using var game = ThreeSeats();
        var card = game.Place(game.Alice, Mauler, ZoneType.Hand);
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        await game.EnterAsync(game.Alice, "Curator of Mysteries");
        game.AddMana(game.Alice, "2");
        game.AddMana(game.Bob, "1U");
        var draws = game.Record<CardDrawnEvent>();
        var cycles = game.Record<CardCycledEvent>();
        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().BeTrue();
        var stack = game.Services.Stack;
        var cycling = new StackEntry(stack.Top!, stack.TopEntryId!.Value);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Script(game.Bob).QueueTargets([cycling]);
            return new PriorityAction.CastSpell(counter, []);
        });
        var resolved = game.Record<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>();

        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
        counter.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        cycles.Should().ContainSingle();
        resolved.Count(e => e.StackObject is TriggeredAbility).Should().Be(1);
        draws.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrawReplacementMayUseDredge_AfterTheDiscardWasReplaced(bool dredge)
    {
        using var game = ThreeSeats();
        await ScenarioKit.PutReplacement(game, game.Bob, "Leyline of the Void");
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var card = game.Place(game.Alice, Mauler, ZoneType.Hand);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        game.Script(game.Alice).QueueYesNo(dredge);
        game.AddMana(game.Alice, "2");
        var discards = game.Record<DiscardedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Exile);
        discards.Should().ContainSingle().Which.ForCycling.Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().Equal(dredge ? imp : top[0]);
        game.Alice.Zones.Library.GetCards().Should().Equal(top.Skip(dredge ? 5 : 1));
        draws.Should().HaveCount(dredge ? 0 : 1);
    }

    [Fact]
    public async Task AnEmptyLibraryLosesOnResolution()
    {
        using var game = new TestGame(alice: new(Deck: []), bob: new(Deck: ScenarioKit.Library));
        var card = game.Place(game.Alice, Mauler, ZoneType.Hand);
        game.AddMana(game.Alice, "2");

        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().BeTrue();
        game.Alice.HasLost.Should().BeFalse();
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ANameRestrictionStopsCyclingInHandUntilItLeaves()
    {
        using var game = ThreeSeats();
        var card = game.Place(game.Alice, Mauler, ZoneType.Hand);
        game.Script(game.Bob).QueueCardName(Mauler);
        var needle = await game.EnterAsync(game.Bob, "Pithing Needle");
        game.AddMana(game.Alice, "2");
        var ability = Cycling(card);

        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(2);
        card.Zone.Should().Be(ZoneType.Hand);

        game.Leave(needle, ZoneType.Exile);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStackCopySurvivesEvenIfTheOwnerConcedes(bool ownerConcedes)
    {
        using var game = ThreeSeats();
        var card = game.Place(game.Alice, Mauler, ZoneType.Hand);
        game.AddMana(game.Alice, "2");
        var cycles = game.Record<CardCycledEvent>();
        var draws = game.Record<CardDrawnEvent>();

        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().BeTrue();
        var stack = game.Services.Stack;
        OntoTheStack.CopyActivation(stack, (StackActivation)stack.Top!, game.Carol, game.Services.EventBus);
        var concession = ownerConcedes ? game.Game.ConcedeWhenNextChecked(game.Alice) : null;
        await game.ResolveAsync();
        if (concession is not null) await concession.WaitAsync(HangGuard.Bound);

        cycles.Should().ContainSingle();
        draws.Select(draw => draw.Player).Should().Equal(ownerConcedes ? [game.Carol] : [game.Carol, game.Alice]);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        stack.GetAll().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResumingAtTheDredgePromptKeepsThePaidCostAndTheChosenDrawOutcome(bool dredge)
    {
        const int seed = 6422;
        LiveTable Position() => LiveTable.Create(new Seat(Hand: [Mauler], Battlefield: ["Forest", "Forest"],
            Graveyard: ["Stinkweed Imp"]), new Seat(), new Seat());
        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        static bool AsksDredge(PromptDto prompt) => prompt.YesNoView?.SourceCardName == "Stinkweed Imp";

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        table.YesNoAnswer = false;
        using var live = table.Facade;
        var card = (Card)table.In(table.Alice, ZoneType.Hand, Mauler);
        GameSnapshot? saved = null;
        string? after = null;
        table.Observe = prompt =>
        {
            if (saved is null && AsksDredge(prompt) && live.LiveStack.CurrentlyResolving is StackActivation)
            {
                card.Zone.Should().Be(ZoneType.Graveyard);
                table.YesNoAnswer = dredge;
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) after ??= Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, Cycling(card).Id)));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        after.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var offer = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) offer = later;
        AsksDredge(offer).Should().BeTrue();
        await replay.SubmitAsync(new ChooseYesNoCommand(dredge) { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) next = later;
        next.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));

        Fingerprint(replay).Should().Be(after);
        replay.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.InstanceId == card.InstanceId);
    }

    [Fact]
    public async Task ASecondForkCanChooseDredgeWithoutChangingItsParent()
    {
        using var game = ThreeSeats();
        var card = game.Place(game.Alice, Mauler, ZoneType.Hand);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var top = game.Alice.Zones.Library.GetCards().First();
        game.AddMana(game.Alice, "2");

        var parent = Fork(game.Game, dredge: false);
        var child = Fork(parent.Game, dredge: true);
        var parentAlice = parent.State.PlayerFor(game.Alice);
        var childAlice = child.State.PlayerFor(parentAlice);
        await CycleIn(child, childAlice);

        childAlice.Zones.Hand.GetCards().Should().ContainSingle().Which.InstanceId.Should().Be(imp.InstanceId);
        parentAlice.Zones.Hand.GetCards().Should().ContainSingle().Which.InstanceId.Should().Be(card.InstanceId);
        parentAlice.ManaPool.Total.Should().Be(2);
        parentAlice.Zones.Library.GetCards().First().InstanceId.Should().Be(top.InstanceId);

        await CycleIn(parent, parentAlice);
        parentAlice.Zones.Hand.GetCards().Should().ContainSingle().Which.InstanceId.Should().Be(top.InstanceId);
        game.Alice.Zones.Hand.GetCards().Should().Equal(card);
        game.Alice.Zones.Graveyard.GetCards().Should().Equal(imp);
        game.Alice.ManaPool.Total.Should().Be(2);

        static SandboxGame Fork(Majik.Core.Game.Game source, bool dredge) => SandboxGame.From(source.Players, new GameRandom(6422),
            _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueYesNo(dredge);
                return script;
            }, source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);

        static async Task CycleIn(SandboxGame fork, Majik.Core.Players.Player player)
        {
            var source = (Card)player.Zones.Hand.GetCards().Single();
            using var scope = fork.Driver.Open();
            (await fork.Driver.ActAsync(player, new PriorityAction.ActivateAbility(Cycling(source), []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
            player.Zones.Graveyard.GetCards().Should().ContainSingle(card => card.InstanceId == source.InstanceId);
            player.ManaPool.IsEmpty.Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public async Task AHandOfTwoDifferentPricesKeepsEachActivationWithItsOwnCard(int count)
    {
        using var game = ThreeSeats();
        var cards = Enumerable.Range(0, count).Select(i => game.Place(game.Alice, i % 2 == 0 ? Mauler : Hundroog, ZoneType.Hand)).ToArray();
        var abilities = cards.Select(Cycling).ToArray();
        abilities.Zip(cards).Should().OnlyContain(pair => ReferenceEquals(pair.First.Source, pair.Second));
        var chosen = cards[^2];
        game.AddMana(game.Alice, "2");

        (await game.ActivateAsync(game.Alice, abilities[^1])).Should().BeFalse("the three-mana card is one short");
        (await game.ActivateAsync(game.Alice, abilities[^2])).Should().BeTrue();
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Graveyard);
        cards.Where(card => card != chosen).Should().OnlyContain(card => card.Zone == ZoneType.Hand);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(count);
    }

    /// <summary>CR 305.6, 614.1c: the lands of the cohort are still played as lands. Cycling is only another thing to do
    /// with the card in hand.</summary>
    [Theory]
    [InlineData("Coastal Peak", true, "UR")]
    [InlineData("Festering Thicket", true, "BG")]
    [InlineData("Glittering Massif", true, "RW")]
    [InlineData("Rain-Slicked Copse", true, "GU")]
    [InlineData("Umbral Expanse", true, "WB")]
    [InlineData("Polluted Mire", true, "B")]
    [InlineData("Blasted Landscape", false, "C")]
    public async Task ALandIsStillPlayed_AndMakesItsPrintedMana(string name, bool tapped, string colors)
    {
        var table = LiveTable.Create(new Seat(Hand: [name]), new Seat());
        using var facade = table.Facade;
        var land = (Land)table.In(table.Alice, ZoneType.Hand, name);
        var cycles = 0;
        facade.EventBus.Subscribe<CardCycledEvent>(_ => cycles++);
        (bool Tapped, string Colors)? entered = null;
        await table.RunAsync(table.InMain(() => new PlayLandCommand(land.InstanceId), () =>
        {
            entered = (land.IsTapped, facade.GetState().Players.SelectMany(p => p.Battlefield.Cards!)
                .Single(c => c.InstanceId == land.InstanceId).ProducedManaColors);
            return null;
        }));

        table.Problems.Should().BeEmpty();
        entered.Should().NotBeNull();
        entered!.Value.Tapped.Should().Be(tapped);
        entered.Value.Colors.Order().Should().Equal(colors.Order());
        cycles.Should().Be(0);
    }

    /// <summary>CR 734.1, 400.2: backing out while paying returns everything, and the opponent has seen neither the
    /// activation nor the card. Paying then discards it in public.</summary>
    [Fact]
    public async Task ACancelledPaymentKeepsTheCardHidden_AndItCanBeCycledAfterwards()
    {
        var table = LiveTable.Create(new Seat(Hand: [Mauler], Battlefield: ["Forest", "Forest", "Island"]), new Seat());
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var card = (Card)table.In(table.Alice, ZoneType.Hand, Mauler);
        var log = new List<string>();
        facade.EventBus.Subscribe<CardCycledEvent>(e => { if (e.Card == card) log.Add("cycled"); });
        facade.EventBus.Subscribe<DiscardedEvent>(e => { if (e.Card == card) log.Add("discarded"); });
        PlayerDto SeenByBob() => facade.GetStateFor(table.Bob.Id)!.Players.Single(p => p.Id == table.Alice.Id);
        bool Hidden() => SeenByBob() is var alice && alice.Hand.Cards.All(c => c.Name == "(hidden)")
            && !alice.Graveyard.Cards.Any(c => c.Name == Mauler);
        var cancelled = 0;
        table.CancelAt = prompt =>
        {
            if (cancelled > 0) return false;
            Hidden().Should().BeTrue("nothing has been paid");
            cancelled++;
            return true;
        };
        (ZoneType Zone, bool Hidden, int Tapped, int Events)? after = null;
        await table.RunAsync(table.InMain(
            () => new ActivateAbilityCommand(card.InstanceId, Cycling(card).Id),
            () =>
            {
                after = (card.Zone, Hidden(), table.Alice.Zones.Battlefield.GetCards().OfType<Land>().Count(l => l.IsTapped), log.Count);
                return new ActivateAbilityCommand(card.InstanceId, Cycling(card).Id);
            }));

        table.Problems.Should().BeEmpty();
        cancelled.Should().Be(1);
        after.Should().Be((ZoneType.Hand, true, 0, 0));
        log.Should().Equal("discarded", "cycled");
        SeenByBob().Graveyard.Cards.Should().ContainSingle(c => c.Name == Mauler);
    }

    /// <summary>CR 119.4, 702.29a: no card of the cohort has a life price, so a definition built here plays it. The life is
    /// paid with the activation, and one life short of the price it cannot be paid.</summary>
    [Theory]
    [InlineData(5, true)]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public async Task ALifePriceIsPaidInFull_OrTheCardStaysInHand(int life, bool paid)
    {
        using var game = new TestGame(alice: new(Life: life, Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var definition = CardDefinition.Creature("Zz Life Cycler", "{4}{G}", 4, 4)
            .WithAbility(new CyclingDef(new CostDef.Life(3)));
        var card = (Card)DefinitionBuild.Build(definition, game.Alice);
        game.Place(game.Alice, card, ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();

        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().Be(paid);
        game.Alice.LifeTotal.Should().Be(paid ? life - 3 : life);
        card.Zone.Should().Be(paid ? ZoneType.Graveyard : ZoneType.Hand);
        draws.Should().BeEmpty();
        // CR 704.5a: paying the last life loses the game before the ability resolves.
        if (life - 3 == 0) return;
        await game.ResolveAsync();
        draws.Should().HaveCount(paid ? 1 : 0);
    }

    private static ActivatedAbility Cycling(Card card) => card.Abilities.OfType<ActivatedAbility>()
        .Should().ContainSingle(a => a.Definition is CyclingDef).Which;

    private static TestGame ThreeSeats() =>
        new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library), carol: new(Deck: ScenarioKit.Library));
}
