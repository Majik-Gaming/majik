using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("round-trips the hybrid discard cost and checks that the card's spell and hand ability generate together")]
public sealed class HandDiscardActivationInAGameTests
{
    internal const string Masterpiece = "Elemental Masterpiece";
    internal const string Procession = "Anointed Procession";
    internal const string RestInPeace = "Rest in Peace";
    internal const string Mako = "Marauding Mako";

    [Theory]
    [InlineData("Creative Outburst")]
    [InlineData(Masterpiece)]
    [InlineData("Magma Opus")]
    public void PrintedTreasureAbilityDefinesAHandActivation(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new ZoneAbilityFamily();
        var line = PrintedLines.Of(row).Single(l => family.Read(row, l) is not null);
        var reading = family.Read(row, line)!;

        family.TryRender(reading).Should().Be(line.RecordText);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        var frame = Assert.IsType<ActivatedAbilityDef>(family.Define(reading)?.Single());
        frame.ActivatedFrom.Should().Be(ZoneType.Hand);
        frame.Costs.Should().Equal(new CostDef.Mana("{U/R}{U/R}"), new CostDef.DiscardSelf());
        frame.Effect.Should().BeOfType<EffectDef.CreatePredefinedTokens>();
        AbilitySource.PrintedLine(frame, out _).Should().Be(line.RecordText);
        var generated = DefinitionGenerator.Generate(row);
        generated.Refusals.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Visionary's Dance", "{2}")]
    [InlineData("Waker of Waves", "{1}{U}")]
    public void ThePrintedLookDefinesAHandActivation(string name, string mana)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new ZoneAbilityFamily();
        var line = PrintedLines.Of(row).Single(l => family.Read(row, l) is not null);

        var frame = Assert.IsType<ActivatedAbilityDef>(family.Define(family.Read(row, line)!)?.Single());
        frame.ActivatedFrom.Should().Be(ZoneType.Hand);
        frame.Costs.Should().Equal(new CostDef.Mana(mana), new CostDef.DiscardSelf());
        frame.Effect.Should().BeOfType<EffectDef.LookAssignments>().Which.Remainder.Should().Be(EffectDef.LookRemainder.ToGraveyard);
        AbilitySource.PrintedLine(frame, out _).Should().Be(line.RecordText);
        DefinitionGenerator.Generate(row).Refusals.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{X}, Discard this card: Create a Treasure token.")]
    [InlineData("{U}, Discard this card: Create a Treasure token. Activate only as a sorcery.")]
    [InlineData("{U}, Discard this card, Discard a card: Create a Treasure token.")]
    [InlineData("{U}, Discard a card: Create a Treasure token.")]
    [InlineData("{U}, Discard this card: Draw a card.")]
    [InlineData("{U}, Discard this card: Create two Treasure tokens.")]
    [InlineData("{2}, Discard this card: Look at the top three cards of your library. Put one of them into your hand and the rest into your graveyard.")]
    [InlineData("{2}, Discard this card: Look at the top two cards of your library. Put one of them into your hand and the other on the bottom of your library.")]
    [InlineData("{2}, Discard this card: Look at the top two cards of your library. Put one of them into your hand and the other into your graveyard. Activate only as a sorcery.")]
    public void NeighboringLinesAreNotDefined(string text) =>
        ZoneAbilityFamily.HandDiscardFrame(text).Should().BeNull();

    [Theory]
    [InlineData(2, "U", "U")]
    [InlineData(4, "U", "R")]
    [InlineData(4, "R", "R")]
    public async Task HybridPaymentDiscardsBeforeTheTreasureAbilityResolves(int seats, string first, string second)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var alice = game.Alice;
        var card = game.Place(alice, Masterpiece, ZoneType.Hand);
        var ability = Ability(card);
        var discards = game.Record<DiscardedEvent>();
        var cycles = game.Record<CardCycledEvent>();
        game.AddMana(alice, first);

        await game.EnterAsync(alice, Procession);
        Offered(game, card).Should().BeFalse();
        (await game.ActivateAsync(alice, ability)).Should().BeFalse();
        card.Zone.Should().Be(ZoneType.Hand);
        alice.ManaPool.Total.Should().Be(1);
        game.AddMana(alice, second);

        Offered(game, card).Should().BeTrue();
        (await game.ActivateAsync(alice, ability)).Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
        alice.ManaPool.Total.Should().Be(0);
        discards.Should().ContainSingle().Which.WasCost.Should().BeTrue();
        cycles.Should().BeEmpty();
        game.AddMana(alice, first);
        game.AddMana(alice, second);
        Offered(game, card).Should().BeFalse();
        (await game.ActivateAsync(alice, ability)).Should().BeFalse();
        alice.ManaPool.Total.Should().Be(2);
        game.Services.Stack.Count.Should().Be(1);
        Treasure(alice).Should().BeEmpty();

        await game.ResolveAsync();
        Treasure(alice).Should().HaveCount(2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSameCardCastsItsSpellWithATokenDoubler(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        await game.EnterAsync(game.Alice, Procession);
        await ScenarioKit.Cast(game, game.Alice, Masterpiece, "5UR");
        await game.ResolveAsync();
        var elementals = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().ToArray();
        elementals.Should().HaveCount(4).And.OnlyContain(token => token.Name == "Elemental Token"
            && token.Power == 4 && token.Toughness == 4 && token.IsToken);
        foreach (var token in elementals)
            token.GetEffectiveColors().Should().BeEquivalentTo(new[] { ManaColor.Blue, ManaColor.Red });
        Treasure(game.Alice).Should().BeEmpty();
    }

    [Fact]
    [SecondEffectCase]
    public async Task ReplacedDiscardPaysOnceAndTheCopyCreatesTreasureForItsController()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var copier = game.Carol;
        await game.EnterAsync(game.Bob, RestInPeace);
        var mako = (Permanent)await game.EnterAsync(game.Alice, Mako);
        var source = game.Place(game.Alice, Masterpiece, ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        var cycles = game.Record<CardCycledEvent>();
        game.AddMana(game.Alice, "UR");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Exile);

        var original = game.Services.Stack.GetAll().OfType<StackActivation>().Single();
        OntoTheStack.CopyActivation(game.Services.Stack, original, copier, game.Services.EventBus);
        await game.ResolveAsync();
        discards.Should().ContainSingle().Which.Should().Match<DiscardedEvent>(e => e.WasCost && e.Card == source);
        cycles.Should().BeEmpty();
        Treasure(game.Alice).Should().ContainSingle();
        Treasure(copier).Should().ContainSingle();
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Fact]
    public async Task AnOpponentCanCounterTheAbilityAfterPayment()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Masterpiece, ZoneType.Hand);
        game.AddMana(game.Alice, "UR");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.Total.Should().Be(0);
        Treasure(game.Alice).Should().BeEmpty();
    }

    [Fact]
    public async Task TheNamedAbilityRestrictionAppliesInHand()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Masterpiece, ZoneType.Hand);
        game.Script(game.Bob).QueueCardName(Masterpiece);
        await game.EnterAsync(game.Bob, "Pithing Needle");
        game.AddMana(game.Alice, "UR");
        Offered(game, source).Should().BeFalse();
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeFalse();
        source.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Total.Should().Be(2);
    }

    [Fact]
    public async Task ForksBindTheDiscardAndCarryThePaidAbilityIndependently()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = game.Place(game.Alice, Masterpiece, ZoneType.Hand);
        game.AddMana(game.Alice, "UR");

        var early = Fork();
        var forkAlice = early.State.PlayerFor(game.Alice);
        var forkCard = (Card)forkAlice.Zones.Hand.GetCards().Single();
        using (early.Driver.Open())
        {
            (await early.Driver.ActAsync(forkAlice, new PriorityAction.ActivateAbility(Ability(forkCard), []))).Should().BeTrue();
        }
        forkCard.Zone.Should().Be(ZoneType.Graveyard);
        source.Zone.Should().Be(ZoneType.Hand);

        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        var pending = Fork();
        pending.State.StackCopyIssues.Should().BeEmpty();
        var pendingAlice = pending.State.PlayerFor(game.Alice);
        pending.Game.Services.Stack.GetEntryIds().Should().Equal(game.Services.Stack.GetEntryIds());
        using (pending.Driver.Open()) await pending.Driver.PriorityRoundAsync();
        Treasure(pendingAlice).Should().ContainSingle();
        Treasure(game.Alice).Should().BeEmpty();

        await game.ResolveAsync();
        Treasure(game.Alice).Should().ContainSingle();
        var late = Fork();
        Treasure(late.State.PlayerFor(game.Alice)).Should().ContainSingle();

        SandboxGame Fork() => SandboxGame.From(game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task AReturnedSourceCanBeDiscardedAgainWhileTheFirstAbilityWaits()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Masterpiece, ZoneType.Hand);
        var firstObject = source.Ref;
        game.AddMana(game.Alice, "UR");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();

        await game.Services.Zones.MoveCardAsync(source, ZoneType.Graveyard, ZoneType.Hand,
            ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice), null, default));
        source.Ref.Should().NotBe(firstObject);
        game.AddMana(game.Alice, "RR");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(2);

        await game.ResolveAsync();
        Treasure(game.Alice).Should().HaveCount(2);
    }

    [Fact]
    public void EveryAffordableHandCardHasItsOwnOffer()
    {
        using var game = new TestGame();
        var expected = Enumerable.Range(0, 40).Select(_ => game.Place(game.Alice, Masterpiece, ZoneType.Hand).InstanceId).ToArray();
        game.AddMana(game.Alice, "UR");
        PriorityLegalActions.Build(game.Context(game.Alice)).ActivatableAbilities.Select(a => a.PermanentInstanceId)
            .Should().BeEquivalentTo(expected);
        PriorityLegalActions.Build(game.Context(game.Bob)).ActivatableAbilities.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelledManaPaymentKeepsTheCardInHand()
    {
        var table = LiveTable.Create(new Seat(Hand: [Masterpiece], Battlefield: ["Island", "Mountain"]), new Seat());
        using var facade = table.Facade;
        var source = (Card)table.In(table.Alice, ZoneType.Hand, Masterpiece);
        var discards = new List<DiscardedEvent>();
        facade.EventBus.Subscribe<DiscardedEvent>(discards.Add);
        var cancelled = false;
        table.CancelAt = prompt => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) && (cancelled = true);

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)), maxTurns: 1);

        table.Problems.Should().BeEmpty();
        cancelled.Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Hand);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(land => !land.IsTapped);
        facade.LiveStack.IsEmpty.Should().BeTrue();
        discards.Should().BeEmpty();
    }

    [Fact]
    public async Task ConcedingDuringPaymentAtFourSeatsPublishesNoDiscard()
    {
        var table = LiveTable.Create(new Seat(Hand: [Masterpiece], Battlefield: ["Island", "Mountain"]),
            new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var source = (Card)table.In(table.Alice, ZoneType.Hand, Masterpiece);
        var discards = new List<DiscardedEvent>();
        facade.EventBus.Subscribe<DiscardedEvent>(discards.Add);
        Task? concession = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == table.Alice.Id && prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                concession ??= facade.ConcedeAsync(table.Alice.Id);
        };
        table.CancelPrompt = prompt => prompt.PlayerId == table.Alice.Id && concession is not null;

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)), maxTurns: 1);

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        table.Alice.HasLost.Should().BeTrue();
        facade.LiveStack.IsEmpty.Should().BeTrue();
        discards.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveAndReplayPreserveThePendingAbilityAndPaidCard()
    {
        const int seed = 124;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var source = (Card)facade.Alice.Zones.Hand.GetCards().Single();
        var ability = Ability(source);
        var saves = new List<(GameSnapshot Save, string Fingerprint, PromptDto Prompt)>();
        var events = new List<(string What, Guid Id)>();
        facade.EventBus.Subscribe<DiscardedEvent>(e =>
        {
            if (e.WasCost && ReferenceEquals(e.Card, source)) events.Add(("discarded", e.Card.InstanceId));
        });
        facade.EventBus.Subscribe<AbilityActivatedEvent>(e => events.Add(("activated", e.Ability.Id)));
        facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card.Name == PredefinedToken.Treasure.TokenName && e.ToZone == ZoneType.Battlefield)
                events.Add(("created", e.Card.InstanceId));
        });
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && ((saves.Count == 0 && table.StackCount == 1) || (saves.Count == 1 && Treasure(facade.Alice).Any())))
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade), prompt));
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)), maxTurns: 1);
        table.Problems.Should().BeEmpty();
        saves.Count.Should().Be(2);
        events.Select(e => e.What).Should().Equal("discarded", "activated", "created");
        events[0].Id.Should().Be(source.InstanceId);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saves[0].Save))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(save, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Fingerprint(replay).Should().Be(saves[0].Fingerprint);
        replay.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(card => card.InstanceId == source.InstanceId);
        replay.LiveStack.Top.Should().BeOfType<StackActivation>();

        var resumedEvents = new List<(string What, Guid Id)>();
        replay.EventBus.Subscribe<DiscardedEvent>(e => resumedEvents.Add(("discarded", e.Card.InstanceId)));
        replay.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card.Name == PredefinedToken.Treasure.TokenName && e.ToZone == ZoneType.Battlefield)
                resumedEvents.Add(("created", e.Card.InstanceId));
        });
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var seat = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
        PromptDto? resumed = null;
        while (replay.LiveStack.Count > 0)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            resumed = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            seat = resumed.PlayerId;
        }
        Fingerprint(replay).Should().Be(saves[1].Fingerprint);
        resumed!.LegalActions.Should().BeEquivalentTo(saves[1].Prompt.LegalActions);
        resumedEvents.Should().Equal(events.Where(e => e.What == "created"));

        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [Masterpiece], Battlefield: ["Island", "Mountain"]), new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryBotTakesTheTreasureOnlyWhileTheSpellIsFarAway(int seats)
    {
        foreach (var archetype in (string[])["Burn", "Prowess", "BorosEnergy", "AzoriusControl", "Default"])
        {
            // Lands in play, lands in hand: short of lands, more lands to play, and enough of them for the spell.
            (await Picks(archetype, 2, 0)).Should().BeOfType<PriorityAction.ActivateAbility>(archetype);
            (await Picks(archetype, 3, 0)).Should().BeOfType<PriorityAction.ActivateAbility>(archetype);
            (await Picks(archetype, 2, 2)).Should().BeOfType<PriorityAction.PassAction>(archetype);
            (await Picks(archetype, 5, 0)).Should().BeOfType<PriorityAction.PassAction>(archetype);
            (await Picks(archetype, 7, 0)).Should().BeOfType<PriorityAction.CastSpell>(archetype);
        }

        async Task<PriorityAction> Picks(string archetype, int inPlay, int inHand)
        {
            using var seating = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            var source = game.Place(game.Alice, Masterpiece, ZoneType.Hand);
            for (var i = 0; i < inPlay; i++) game.Place(game.Alice, i % 2 == 0 ? "Island" : "Mountain");
            for (var i = 0; i < inHand; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
            var policy = new PriorityPolicy(ArchetypeWeights.ForArchetype(archetype));
            var pick = policy.Pick(game.Context(game.Alice), game.Alice);
            if (pick is PriorityAction.PlayLand)
            {
                (await game.ActAsync(game.Alice, pick)).Should().BeTrue();
                pick = policy.Pick(game.Context(game.Alice), game.Alice);
            }
            if (pick is PriorityAction.PassAction) return pick;
            (await game.ActAsync(game.Alice, pick)).Should().BeTrue();
            await game.ResolveAsync();
            source.Zone.Should().Be(ZoneType.Graveyard);
            Treasure(game.Alice).Should().HaveCount(pick is PriorityAction.ActivateAbility ? 1 : 0);
            return pick;
        }
    }

    private static bool Offered(TestGame game, Card card) =>
        PriorityLegalActions.Build(game.Context(game.Alice)).ActivatableAbilities.Any(a => a.PermanentInstanceId == card.InstanceId);

    private static ActivatedAbility Ability(Card card) => card.Abilities.OfType<ActivatedAbility>().Single();
    private static IEnumerable<ICard> Treasure(Player player) => player.Zones.Battlefield.GetCards().Where(card => card.Name == PredefinedToken.Treasure.TokenName);
    private static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
