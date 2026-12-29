using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.StateMachine;
using Majik.Core.Keywords;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(SuspendKeywordFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class SuspendDefinitionsInAGameTests
{
    internal const string FamilyId = "line." + SuspendKeywordFamily.FamilyName;
    internal const string Tax = "Sphere of Resistance";
    private const string Vision = "Ancestral Vision";
    private const string Creature = "Durkwood Baloth";
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(SuspendKeywordFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Abilities.OfType<SuspendDef>().Any() == true;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 4));

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [SecondEffectCase]
    public async Task ThePrintedCardSuspendsAndCastsBesideATaxAtTwoAndFourSeats(string name)
    {
        await Play(name, 2);
        await Play(name, 4);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [SecondEffectCase]
    public async Task ThePrintedCardHandlesResponsesAndDepartureAtTwoAndFourSeats(string name)
    {
        foreach (int seats in new[] { 2, 4 })
        {
            await Play(name, seats, Interaction.Counterspell);
            await Play(name, seats, Interaction.RemoveTimeCounters);
            await Play(name, seats, Interaction.OwnerConcedes);
        }
    }

    // CR 603.4: the condition is checked at entry and again when the trigger resolves.
    [Trait("ReleaseCohort", "check")]
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    public async Task NantukoShamanChecksItsControllersLandsAtBothTimes(int seats, bool tappedBefore, bool tapInResponse)
    {
        using var game = Table.New(atLeast: seats, deck: ScenarioKit.Library);
        var own = (Permanent)game.Place(game.Alice, "Forest");
        var opposing = (Permanent)game.Place(game.Bob, "Forest");
        using (game.Game.EnterScope())
        {
            opposing.Tap();
            if (tappedBefore) own.Tap();
        }
        var hand = game.Alice.Zones.Hand.Count;
        var added = game.Record<Majik.Core.Domain.DomainEvents.StackObjectAddedEvent>();
        var shaman = await game.EnterAsync(game.Alice, "Nantuko Shaman");
        if (tapInResponse)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which.Source.Should().BeSameAs(shaman);
                own.Tap();
                return PriorityAction.Pass;
            });
        await game.ResolveAsync();

        added.Count(e => e.StackObject is TriggeredAbility trigger && ReferenceEquals(trigger.Source, shaman))
            .Should().Be(tappedBefore ? 0 : 1);
        (game.Alice.Zones.Hand.Count - hand).Should().Be(tappedBefore || tapInResponse ? 0 : 1);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task EveryReadingPlaysItsWholeCostAndCountsDown()
    {
        var proof = ProofRunner.For(new SuspendProof());
        foreach (var reading in proof.PoolReadings)
            await proof.Baseline(reading);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task AncestralVisionTargetsAnotherPlayerOnlyWhenCast() => Play(Vision, 3);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public void ACopyHasTheAbilitiesAndKeepsItsPhysicalCardsCastingCost()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, Creature);
        using var scope = game.Game.EnterScope();
        var copy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);

        copy.HasEffectiveKeyword("Suspend").Should().BeTrue();
        PrintTriggers(copy);
        copy.PrintedSuspend.Should().BeNull();
    }

    [Fact]
    public async Task AncestralVisionCannotBeCastForZeroButCanBeCastByAnotherEffect()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Island", "Forest", "Mountain"]));
        var card = (Card)game.Place(game.Alice, Vision, ZoneType.Hand);
        card.ManaCost.Should().BeEmpty();
        card.ManaCostValue.TotalValue.Should().Be(0);
        CardColors.GetColors(card).Should().Equal(ManaColor.Blue);
        (await game.CastAsync(game.Alice, card)).Should().BeFalse();
        card.Zone.Should().Be(ZoneType.Hand);

        game.Script(game.Alice).QueueTargets([game.Bob]);
        using var scope = game.Game.EnterScope();
        (await game.Context().CastWhileResolving!(game.Alice, card, EffectCast.WithoutPaying(), CancellationToken.None))
            .Should().BeTrue();
        card.WasCastFromSuspend.Should().BeFalse();
        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().HaveCount(3);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpposingTeferiGatesSuspendEvenWithFlashPermission(bool teferi)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Yeva, Nature's Herald");
        if (teferi) game.Place(game.Bob, "Teferi, Time Raveler");
        var card = game.Place(game.Alice, Creature, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.End);
        game.AddMana(game.Alice, "{G}");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: PrintedCastCosts.Suspend(card)))).Should().Be(!teferi);
        card.Zone.Should().Be(teferi ? ZoneType.Hand : ZoneType.Exile);
    }

    [Fact]
    public void AnExiledCardWithoutSuspendShowsItsTimeCounters()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Grizzly Bears"]), new Seat());
        using var facade = table.Facade;
        var card = (Card)table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        facade.Game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile);
        card.AddExileTimeCounters(2);

        facade.GetState().Players.Single(p => p.Id == table.Alice.Id).Exile.Cards
            .Single(c => c.InstanceId == card.InstanceId).Counters.Should().Contain("Time", 2);
        card.IsSuspended.Should().BeFalse();
    }

    [Fact]
    public Task AncestralVisionLosesItsTargetBeforeItResolves() => Play(Vision, 3, Interaction.TargetConcedes);

    [Fact]
    public async Task AncestralVisionsSecondDrawWaitsForTheTargetsDredgeChoice()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: [.. Enumerable.Repeat("Island", 8)]));
        var top = game.Bob.Zones.Library.GetCards().ToArray();
        var imp = game.Place(game.Bob, "Stinkweed Imp", ZoneType.Graveyard);
        var draws = game.Record<CardDrawnEvent>();
        var card = game.Place(game.Alice, Vision, ZoneType.Hand);
        game.AddMana(game.Alice, "{U}");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: PrintedCastCosts.Suspend(card)))).Should().BeTrue();
        var dredge = new SecondDrawDredge();
        game.SetAgent(game.Bob, dredge);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        for (int upkeep = 0; upkeep < 3; upkeep++)
        {
            game.SetTurn(game.Alice, turn: upkeep * 2 + 3);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }
        draws.Should().BeEmpty();
        game.SetTurn(game.Alice, turn: 9);
        var resolving = game.BeginStepAsync(StepStateType.Upkeep);
        try
        {
            (await Task.WhenAny(resolving, dredge.Asked.Task).WaitAsync(HangGuard.Bound)).Should().BeSameAs(dredge.Asked.Task);
            draws.Select(draw => draw.Card).Should().Equal(top[0]);
        }
        finally
        {
            dredge.Answer.TrySetResult(true);
            await resolving.WaitAsync(HangGuard.Bound);
        }

        draws.Select(draw => draw.Card).Should().Equal(top[0], top[6]);
        game.Bob.Zones.Hand.GetCards().Should().Contain(imp);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    private sealed class SecondDrawDredge : StubAgent, IPlayerAgent
    {
        private int _offers;
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            if (++_offers == 1) return Task.FromResult(false);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    internal static Task Play(string name, int seats, Action<LiveTable>? check = null) =>
        Play(name, seats, Interaction.Tax, check);

    private enum Interaction { Tax, Counterspell, RemoveTimeCounters, OwnerConcedes, TargetConcedes }

    private static async Task Play(string name, int seats, Interaction interaction, Action<LiveTable>? check = null)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var expected = SuspendOracleParser.TryParse(row.OracleText)!;
        var alice = new Seat(Hand: [name],
            Battlefield: ["Plains", "Plains", "Island", "Island", "Swamp", "Mountain", "Mountain", "Wastes",
                .. Enumerable.Repeat("Forest", Math.Max(1, expected.AlternativeManaCost.Green)), "Grizzly Bears"], Wastes: 32);
        var bob = new Seat(Hand: interaction == Interaction.Counterspell ? ["Counterspell"] : [],
            Battlefield: [Tax, "Hill Giant", "Sol Ring", "Island", "Island", "Island"], Wastes: 32);
        var table = seats switch
        {
            2 => LiveTable.Create(alice, bob),
            3 => LiveTable.Create(alice, bob, new Seat(Wastes: 32)),
            _ => LiveTable.Create(alice, bob, new Seat(Wastes: 32), new Seat(Wastes: 32)),
        };
        using var facade = table.Facade;
        if (seats == 4) Table.Count();
        var card = (Card)table.In(table.Alice, ZoneType.Hand, name);
        PrintTriggers(card);
        card.PrintedSuspend!.TimeCounters.Should().Be(expected.TimeCounters);
        card.PrintedSuspend.AlternativeManaCost.Should().Be(expected.AlternativeManaCost);
        var target = seats == 3 ? table.Carol : table.Bob;
        table.PreferTargets.Add(target.Id);
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, "Hill Giant").InstanceId);
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, "Sol Ring").InstanceId);
        var drain = new List<SuspendCounterDrainedEvent>();
        facade.EventBus.Subscribe<SuspendCounterDrainedEvent>(e => { if (e.Card == card) drain.Add(e); });
        var castTurn = (interaction is Interaction.RemoveTimeCounters or Interaction.OwnerConcedes
            ? 1 : expected.TimeCounters) * seats + 1;
        var counter = interaction == Interaction.Counterspell ? table.In(table.Bob, ZoneType.Hand, "Counterspell") : null;
        var removedOutsideUpkeep = false;
        var drawsWhileOnStack = 0;
        if (interaction == Interaction.TargetConcedes)
            facade.EventBus.Subscribe<CardDrawnEvent>(draw =>
            {
                if (draw.Player == target && card.Zone == ZoneType.Stack) drawsWhileOnStack++;
            });
        Task? concession = null;
        var paidTax = false;
        var targetHand = -1;
        table.Observe = p =>
        {
            if (p.PlayerId == table.Bob.Id && card.Zone == ZoneType.Exile
                && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                if (interaction == Interaction.OwnerConcedes && concession is null)
                    concession = facade.ConcedeAsync(table.Alice.Id);
                if (interaction == Interaction.RemoveTimeCounters && !removedOutsideUpkeep
                    && facade.LiveStack.Top is TriggeredAbility { Source: var source } && source == card)
                {
                    removedOutsideUpkeep = true;
                    var context = ResolutionContext.For(table.Bob, null, null, null);
                    card.RemoveExileTimeCountersAsync(expected.TimeCounters, context).GetAwaiter().GetResult()
                        .Should().Be(expected.TimeCounters);
                }
            }
            if (interaction == Interaction.TargetConcedes && concession is null && p.PlayerId == table.Bob.Id
                && card.Zone == ZoneType.Stack && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                concession = facade.ConcedeAsync(target.Id);
            if (p.PlayerId == table.Alice.Id && facade.CurrentPhase == StepStateType.Upkeep
                && card.Zone == ZoneType.Stack && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                paidTax |= table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Any(c => c.IsTapped);
                targetHand = target.Zones.Hand.GetCards().Count();
            }
            if (p.PlayerId == table.Alice.Id && p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                facade.GetState().TurnNumber.Should().Be(castTurn, "the suspend action has no targets");
        };
        await table.RunAsync(prompt =>
        {
            var options = prompt.LegalActions?.CastOptions?.Where(o => o.CardInstanceId == card.InstanceId).ToArray() ?? [];
            if (card.Zone == ZoneType.Hand && string.IsNullOrEmpty(row.ManaCost))
                options.Should().OnlyContain(o => o.Kind == "Suspend");
            return options.FirstOrDefault(o => o.Kind == "Suspend") is { } option
                ? new CastSpellCommand(card.InstanceId, [], null, null, option.Id)
                : null;
        }, _ =>
        {
            if (counter?.Zone != ZoneType.Hand || facade.LiveStack.Top is not StackSpell spell || spell.Card != card)
                return null;
            table.PreferTargets.Insert(0, facade.LiveStack.TopEntryId!.Value);
            return LiveTable.Cast(counter);
        }, maxTurns: castTurn);

        if (interaction == Interaction.OwnerConcedes)
        {
            concession.Should().NotBeNull();
            await concession!;
            table.Alice.HasLost.Should().BeTrue();
            if (seats > 2) card.HasLeftTheGame.Should().BeTrue();
            drain.Should().BeEmpty();
            table.Problems.Should().OnlyContain(problem => problem.StartsWith("PassPriorityCommand rejected", StringComparison.Ordinal));
            return;
        }

        if (interaction == Interaction.TargetConcedes)
        {
            concession.Should().NotBeNull();
            await concession!;
            target.HasLost.Should().BeTrue();
            drawsWhileOnStack.Should().Be(0);
            card.Zone.Should().Be(ZoneType.Graveyard);
            table.Problems.Should().OnlyContain(problem => problem.StartsWith("PassPriorityCommand rejected", StringComparison.Ordinal));
            return;
        }

        table.Problems.Should().BeEmpty(name);
        if (interaction == Interaction.RemoveTimeCounters) removedOutsideUpkeep.Should().BeTrue();
        drain.Should().ContainSingle(name);
        paidTax.Should().BeTrue("the spell cast from exile pays the tax");
        if (counter is not null)
        {
            counter.Zone.Should().Be(ZoneType.Graveyard);
            card.Zone.Should().Be(ZoneType.Graveyard);
            return;
        }
        card.Zone.Should().Be(card is Permanent ? ZoneType.Battlefield : ZoneType.Graveyard, name);
        card.SuspendTimeCounters.Should().BeNull();
        if (card is Permanent body && card.HasType(CardType.Creature))
            body.HasEffectiveKeyword("Haste").Should().BeTrue();
        if (name == Vision)
            target.Zones.Hand.GetCards().Should().HaveCount(targetHand + 3);
        check?.Invoke(table);
    }

    private static void PrintTriggers(Card card) =>
        card.Abilities.OfType<TriggeredAbility>().Select(a => a.Program).OfType<TriggerProgram.SuspendProgram>()
            .Select(p => p.Kind).Should().Equal(SuspendTrigger.Upkeep, SuspendTrigger.LastCounter);
}
