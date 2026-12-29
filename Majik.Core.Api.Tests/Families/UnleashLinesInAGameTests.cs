using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.98a: the entry choice and the current counter restriction on the named build.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(UnleashFamily))]
[PlaysFamily("unleash")]
public sealed partial class UnleashLinesInAGameTests
{
    private const string Cackler = "Rakdos Cackler";
    private const string Keyword = "Unleash";
    private static readonly UnleashFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        foreach (var fourSeats in new[] { false, true })
        {
            await CastAndDefend(name, accept: false, threeSeats: false, fourSeats: fourSeats);
            await CastAndDefend(name, accept: true, threeSeats: false, fourSeats: fourSeats);
        }
    }, containedFaults: true);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachNamedCardCanDeclineAndBlockOrAcceptAndBeRefused(string name)
    {
        await CastAndDefend(name, accept: false, threeSeats: false);
        await CastAndDefend(name, accept: true, threeSeats: true);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ClaimedCardsPassTheDeckGate(int seats)
    {
        var entries = Family.PlayedCards().Select(name => new DeckListEntry(name, 1)).ToList();
        Assert.NotEmpty(entries);
        entries.Add(new DeckListEntry("Swamp", 60 - entries.Count));
        Assert.Empty(DeckCheck.Problems(entries, [], GameFormat.Legacy, EmbeddedCardRepository.Shared, seats));
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, Cackler, Keyword)]
    public async Task TheEntryCounterRulesOutADeclarationButDoesNotUndoAnExistingBlock()
    {
        await CastAndDefend(Cackler, accept: true, threeSeats: false);
        await CastAndDefend(Cackler, accept: false, threeSeats: false, addAfterBlock: true);
    }

    private static async Task CastAndDefend(string name, bool accept, bool threeSeats, bool addAfterBlock = false, bool fourSeats = false)
    {
        var defender = new Seat(Hand: [name], Battlefield: ["Mountain", "Mountain", "Mountain", "Swamp", "Swamp", "Swamp"]);
        var attacker = new Seat(Battlefield: ["Grizzly Bears"]);
        var table = fourSeats ? LiveTable.Create(defender, attacker, new Seat(), new Seat())
            : threeSeats ? LiveTable.Create(defender, attacker, new Seat()) : LiveTable.Create(defender, attacker);
        using var game = table.Facade;
        var bearer = (Permanent)table.In(table.Alice, ZoneType.Hand, name);
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.YesNoAnswer = accept;
        table.BobAttacks.Add((bears.InstanceId, () => table.Alice.Id));
        table.Blocks.Add((bearer.InstanceId, bears.InstanceId));
        var sawBlocks = false;
        table.Observe = prompt =>
        {
            if (prompt.BlockOptions is { } options)
            {
                Assert.Equal(table.Alice.Id, prompt.PlayerId);
                Assert.Equal(bears.InstanceId, Assert.Single(prompt.AttackerIds!));
                Assert.Equal(!accept, options.Any(o => o.BlockerId == bearer.InstanceId && o.AttackerIds.Contains(bears.InstanceId)));
                Assert.Equal(!accept, prompt.EligibleBlockerIds!.Contains(bearer.InstanceId));
                Assert.Equal(accept ? 1 : 0, bearer.Counters.Count(CounterType.PlusOnePlusOne));
                return;
            }
            if (sawBlocks || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || game.CurrentPhase != StepStateType.DeclareBlockers) return;
            sawBlocks = true;
            if (accept)
                Assert.Empty(game.Game.Combat!.BlockingCreatures());
            else
                Assert.Same(bearer, Assert.Single(game.Game.Combat!.BlockingCreatures()));
            if (!addAfterBlock) return;
            CountersService.Add(bearer, CounterType.PlusOnePlusOne);
            Assert.Same(bearer, Assert.Single(game.Game.Combat!.BlockingCreatures()));
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(bearer)), maxTurns: 2);

        Assert.Single(table.Prompts, p => p.YesNoView?.Question.StartsWith("Unleash:", StringComparison.Ordinal) == true);
        Assert.Single(table.Prompts, p => p.BlockOptions is not null);
        Assert.True(sawBlocks, string.Join(Environment.NewLine, table.Problems));
        if (accept)
            Assert.StartsWith("DeclareBlockersCommand rejected:", Assert.Single(table.Problems));
        else
            Assert.Empty(table.Problems);
    }

    [Theory]
    [InlineData(Cackler)]
    [InlineData("Chaos Imps")]
    public async Task TheCurrentCounterCountControlsBlocksAndLeavesAttacksLegal(string name)
    {
        using var game = new TestGame();
        var choices = new List<YesNo>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is YesNo { Context.Reason: DecisionReason.AsEnters } choice)
                choices.Add(choice);
        };
        game.Script(game.Bob).QueueYesNo(false);
        var blocker = (Permanent)await game.EnterAsync(game.Bob, name);
        Assert.Same(blocker, Assert.Single(choices).Context.Entering);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var plan = new BlockPlan([new(blocker, attacker)]);
        var offer = BlockingRestrictionInAGameTests.Request(game, game.Bob, attacker);
        Assert.Null(offer.Check(plan));

        CountersService.Add(blocker, CounterType.Charge);
        Assert.Null(offer.Check(plan));
        CountersService.Add(blocker, CounterType.PlusOnePlusOne, 2, putBy: game.Alice);
        Assert.NotNull(offer.Check(plan));
        blocker.ClearSummoningSickness();
        Assert.True(BlockLegality.CanAttack(blocker, out _));

        CountersService.Remove(blocker, CounterType.PlusOnePlusOne);
        Assert.NotNull(offer.Check(plan));
        CountersService.Add(blocker, CounterType.MinusOneMinusOne);
        Assert.True(game.CheckStateBasedActions());
        Assert.Equal(0, blocker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Null(offer.Check(plan));
    }

    [Fact]
    public async Task ControlCopyLossAndGrantUseTheCurrentObjectsAbility()
    {
        using var game = new TestGame(carol: new());
        game.Script(game.Bob).QueueYesNo(true);
        var original = (Permanent)await game.EnterAsync(game.Bob, Cackler);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects;
        effects.Register(ControlEffects.Gain(original, game.Carol));
        Assert.Same(game.Carol, original.Controller);
        Assert.False(BlockLegality.CanBlock(original, attacker, out _));

        var loss = AbilityEffects.LoseAll(original);
        effects.Register(loss);
        Assert.True(BlockLegality.CanBlock(original, attacker, out _));
        effects.Unregister(loss);
        Assert.False(BlockLegality.CanBlock(original, attacker, out _));

        game.Script(game.Bob).QueueFromPile(original);
        game.Script(game.Bob).QueueYesNo(false);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        Assert.Equal(Cackler, copy.GetEffectiveName());
        Assert.Equal(0, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(BlockLegality.CanBlock(copy, attacker, out _));
        CountersService.Add(copy, CounterType.PlusOnePlusOne);
        Assert.False(BlockLegality.CanBlock(copy, attacker, out _));

        var ordinary = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CountersService.Add(ordinary, CounterType.PlusOnePlusOne);
        Assert.True(BlockLegality.CanBlock(ordinary, attacker, out _));
        var grant = AbilityEffects.Grant(ordinary, Keyword);
        effects.Register(grant);
        Assert.False(BlockLegality.CanBlock(ordinary, attacker, out _));
        effects.Unregister(grant);
        Assert.True(BlockLegality.CanBlock(ordinary, attacker, out _));

        // CR 707.2 — a permanent that becomes a copy keeps its counters and has only the copied abilities.
        CopyEffects.RegisterCopy(effects, original, attacker);
        Assert.Equal(1, original.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(BlockLegality.CanBlock(original, attacker, out _));
        CopyEffects.RegisterCopy(effects, ordinary, copy);
        Assert.False(BlockLegality.CanBlock(ordinary, attacker, out _));
    }

    /// <summary>CR 509.1b–c — a requirement asks only for the blocks the restriction leaves, in the game and in a fork of it.</summary>
    [Fact]
    public async Task ARequirementToBlockAsksOnlyForTheCreatureWithoutTheCounterHereAndInAFork()
    {
        using var game = new TestGame();
        game.Script(game.Bob).QueueYesNo(false);
        var declined = (Permanent)await game.EnterAsync(game.Bob, Cackler);
        game.Script(game.Bob).QueueYesNo(true);
        var accepted = (Permanent)await game.EnterAsync(game.Bob, Cackler);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "MustBeBlockedByAllAble"));
        var fork = SandboxGame.From(game.Players, new GameRandom(6453), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Permanent Forked(Permanent live) => (Permanent)fork.State.CardMap[live.InstanceId];

        OnlyTheDeclinedOneMustBlock(game.Services, game.Bob, attacker, declined, accepted);
        OnlyTheDeclinedOneMustBlock(fork.Game.Services, Forked(accepted).Controller!, Forked(attacker), Forked(declined), Forked(accepted));

        // The counter that leaves in the fork frees that creature there and nowhere else.
        CountersService.Remove(Forked(accepted), CounterType.PlusOnePlusOne);
        Assert.Equal(2, Offer(fork.Game.Services, Forked(accepted).Controller!, Forked(attacker)).RequirementsToObey);
        OnlyTheDeclinedOneMustBlock(game.Services, game.Bob, attacker, declined, accepted);

        // Menace as well: the one creature left can't block alone, so nothing is required.
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "Menace"));
        var menace = Offer(game.Services, game.Bob, attacker);
        Assert.Equal(0, menace.RequirementsToObey);
        Assert.Null(menace.Check(BlockPlan.None));
        Assert.NotNull(menace.Check(new BlockPlan([new(declined, attacker), new(accepted, attacker)])));

        static BlockRequest Offer(GameServices services, Player defender, Permanent attacker) =>
            new(defender, [attacker], CombatDeclarationRules.EligibleBlockers(defender, services.Effects),
                services.Effects, services.AttackRestrictions);

        static void OnlyTheDeclinedOneMustBlock(GameServices services, Player defender, Permanent attacker,
            Permanent declined, Permanent accepted)
        {
            var offer = Offer(services, defender, attacker);
            Assert.Same(declined, Assert.Single(offer.Eligible));
            Assert.Equal(1, offer.RequirementsToObey);
            Assert.NotNull(offer.Check(BlockPlan.None));
            Assert.Null(offer.Check(new BlockPlan([new(declined, attacker)])));
            Assert.NotNull(offer.Check(new BlockPlan([new(declined, attacker), new(accepted, attacker)])));
            Assert.Same(declined, Assert.Single(offer.Repair(BlockPlan.None).Blockers).Blocker);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotBlocksWithTheSameCreatureOnlyAfterBlinkAndDecline(bool blink)
    {
        using var game = new TestGame(bob: new TestSeat(Life: 1));
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Bob).QueueYesNo(true);
        var blocker = (Permanent)await game.EnterAsync(game.Bob, Cackler);
        if (blink)
        {
            var old = blocker.Ref;
            game.Leave(blocker, ZoneType.Exile);
            game.Script(game.Bob).QueueYesNo(false);
            await game.Services.Zones.MoveCardAsync(blocker, ZoneType.Exile, ZoneType.Battlefield,
                ResolutionContext.For(game.Bob, null, game.Context(), null), game.Bob);
            Assert.NotEqual(old, blocker.Ref);
        }
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(blocker, 0, 2));
        game.SetAgent(game.Bob, BotSeat.Create(game.Bob, "Unleash proof", seed: 6453));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        await game.PlayFromStartAsync();
        Assert.Equal(blink ? 1 : -1, game.Bob.LifeTotal);
    }

    [Fact]
    public void EveryStandaloneOccurrenceRoundTrips()
    {
        var matches = FamilyCards.PoolLines()
            .SelectMany(row => row.Lines.Select(line => (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(match => match.Reading is not null).ToArray();
        Assert.Equal(14, matches.Length);
        foreach (var (card, line, reading) in matches)
        {
            Assert.Equal("family:unleash(this)", Family.Cite(reading!));
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading!), card));
            Assert.Equal(line.RecordText, Family.TryRender(reading!));
        }
    }
}
