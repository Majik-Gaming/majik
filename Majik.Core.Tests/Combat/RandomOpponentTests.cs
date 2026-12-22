using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tests.Multiplayer;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// "Choose an opponent at random. This creature attacks that player this combat if able": the opponent is chosen as the
/// ability resolves (CR 608.2d), from the opponents still in the game (CR 800.4a) of the ability's controller
/// (CR 603.3a), with one draw of the game's public random stream when there are two or more and none otherwise.
/// </summary>
public sealed class RandomOpponentTests
{
    private sealed record Only(Func<Guid[]> Who) : OpponentFilterDef
    {
        internal override bool Allows(EffectContext context, Player opponent) => Who().Contains(opponent.Id);
    }

    private sealed record Run(Action What) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            What();
            return ValueTask.CompletedTask;
        }
    }

    private static TestGame Table(int seats = 3, int seed = 1)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null, seed: seed);
    }

    private static EffectDef Attacks => new EffectDef.AttackChosenPlayerThisCombat(Affected.ThisObject.ThisCreature);

    private static Creature Hellion(TestGame table, Player controller, EffectDef? effect = null)
    {
        var definition = CardDefinition.Creature("Fixture Hellion", "", 2, 2);
        definition.WithAbility(new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.BeginningOfCombat),
            effect ?? new EffectDef.ChooseRandomOpponent(Attacks)));
        return table.Place(controller, (Creature)DefinitionBuild.Build(definition.Build(), controller));
    }

    private static AttackRequest Request(TestGame table, Player active, params Permanent[] eligible) =>
        new(active, eligible, table.Players, table.Services.Effects, table.Services.AttackRestrictions);

    private static async Task<AttackRequest> BeginCombat(TestGame table, Player active, params Permanent[] eligible)
    {
        table.SetTurn(active);
        await table.BeginStepAsync(StepStateType.BeginningOfCombat);
        return Request(table, active, eligible);
    }

    /// <summary>The opponents the creature is required to attack, one entry per requirement.</summary>
    private static List<Player> Named(TestGame table, Player controller, Permanent creature) => table.Players
        .SelectMany(player => Enumerable.Repeat(player, table.Services.Effects.DirectedAttacksObeyed(creature, player)))
        .ToList();

    private static void Concede(TestGame table, Player player)
    {
        _ = table.Game.ConcedeWhenNextChecked(player);
        table.CheckStateBasedActions();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task RuhanMustAttackAChosenOpponent(int seats)
    {
        using var table = Table(seats);
        var a = table.Alice;
        var ruhan = (Creature)table.Enter(a, "Ruhan of the Fomori");

        var request = await BeginCombat(table, a, ruhan);

        Assert.Same(ruhan, Assert.Single(request.MustAttack));
        Assert.Single(Named(table, a, ruhan));
    }

    [Fact]
    [ThreeSeatProof("Ruhan of the Fomori", 1, OpponentWordings.AnOpponent)]
    public async Task RuhanAtThreeSeatsAttacksWhicheverOpponentWasChosen()
    {
        var reached = new HashSet<string>();
        for (var seed = 1; seed <= 16; seed++)
        {
            using var table = Table(3, seed);
            var a = table.Alice;
            table.Enter(a, "Ruhan of the Fomori");
            var ruhan = a.Zones.Battlefield.CardsView.OfType<Creature>().Single();
            ruhan.ClearSummoningSickness();
            table.SetAgent(a, new HeuristicBotAgent());
            var attacks = table.Record<CreatureAttacksEvent>();

            await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

            var defender = (Player)Assert.Single(attacks).DefendingPlayerOrPlaneswalker;
            Assert.NotSame(a, defender);
            reached.Add(defender.Name);
        }

        Assert.Equal(2, reached.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnOpponentIsChosenAndAttacked(int seats)
    {
        using var table = Table(seats);
        var a = table.Alice;
        var creature = Hellion(table, a);

        var request = await BeginCombat(table, a, creature);

        var chosen = Assert.Single(Named(table, a, creature));
        Assert.NotSame(a, chosen);
        Assert.Same(creature, Assert.Single(request.MustAttack));
        Assert.Same(chosen, Assert.Single(request.Repair(CombatPlan.None).Attackers).DefendingPlayerOrPlaneswalker);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task EveryOpponentIsReachedAcrossSeeds(int seats)
    {
        var reached = new HashSet<string>();
        for (var seed = 1; seed <= 40; seed++)
        {
            using var table = Table(seats, seed);
            var creature = Hellion(table, table.Alice);
            await BeginCombat(table, table.Alice, creature);
            reached.Add(Assert.Single(Named(table, table.Alice, creature)).Name);
        }

        Assert.Equal(seats - 1, reached.Count);
        Assert.DoesNotContain("Alice", reached);
    }

    /// <summary>Two tables with one seed: the second draws by hand what the first is expected to have drawn, so the next
    /// number of each stream is the same only when the counts agree.</summary>
    private static async Task DrawsExactly(int draws, int candidates, Func<TestGame, Task> play, int seats)
    {
        int played, expected;
        using (var table = Table(seats))
        {
            await play(table);
            played = GameRandomRegistry.ForPublic(table.Alice).Next(1_000_000);
        }

        using (var table = Table(seats))
        {
            var stream = GameRandomRegistry.ForPublic(table.Alice);
            for (var i = 0; i < draws; i++) stream.Next(candidates);
            expected = stream.Next(1_000_000);
        }

        Assert.Equal(expected, played);
    }

    [Theory]
    [InlineData(2, 1, 0)]
    [InlineData(3, 2, 1)]
    [InlineData(4, 3, 1)]
    public async Task OneDrawForTwoOrMoreCandidatesAndNoneForOne(int seats, int candidates, int draws) =>
        await DrawsExactly(draws, candidates, async table =>
        {
            var creature = Hellion(table, table.Alice);
            await BeginCombat(table, table.Alice, creature);
        }, seats);

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task APlayerWhoLeftIsNeverChosen(int seats)
    {
        for (var seed = 1; seed <= 12; seed++)
        {
            using var table = Table(seats, seed);
            var creature = Hellion(table, table.Alice);
            Concede(table, table.Bob);

            await BeginCombat(table, table.Alice, creature);

            Assert.NotSame(table.Bob, Assert.Single(Named(table, table.Alice, creature)));
        }
    }

    [Fact]
    public async Task TheLastOpponentStandingIsChosenWithNoDraw() =>
        await DrawsExactly(0, 2, async table =>
        {
            var creature = Hellion(table, table.Alice);
            Concede(table, table.Bob);
            await BeginCombat(table, table.Alice, creature);
            Assert.Same(table.Carol, Assert.Single(Named(table, table.Alice, creature)));
        }, 3);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WithNoCandidateOnlyTheOtherwiseInstructionRunsAndNothingIsDrawn(int seats)
    {
        var ran = 0;
        var then = 0;
        await DrawsExactly(0, 2, async table =>
        {
            var creature = Hellion(table, table.Alice,
                new EffectDef.ChooseRandomOpponent(new Run(() => then++))
                {
                    Among = new Only(() => []), Otherwise = new Run(() => ran++),
                });
            await BeginCombat(table, table.Alice, creature);
            Assert.Empty(Named(table, table.Alice, creature));
        }, seats);

        Assert.Equal(0, then);
        Assert.True(ran > 0);
    }

    [Fact]
    public async Task AFilterNarrowsTheCandidatesAndTheOtherwiseInstructionDoesNotRun()
    {
        using var table = Table(4);
        var (a, c) = (table.Alice, table.Carol);
        var otherwise = 0;
        var creature = Hellion(table, a,
            new EffectDef.ChooseRandomOpponent(Attacks)
            {
                Among = new Only(() => [c.Id]), Otherwise = new Run(() => otherwise++),
            });

        await BeginCombat(table, a, creature);

        Assert.Same(c, Assert.Single(Named(table, a, creature)));
        Assert.Equal(0, otherwise);
    }

    [Fact]
    public async Task TheAbilitysControllerChoosesAmongTheirOwnOpponents()
    {
        using var table = Table(2);
        var (a, b) = (table.Alice, table.Bob);
        var creature = Hellion(table, a);
        creature.ChangeController(b);

        await BeginCombat(table, b, creature);

        Assert.Same(a, Assert.Single(Named(table, b, creature)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceThatLeftBeforeItResolvesGetsNoRequirement(bool returns)
    {
        using var table = Table();
        var a = table.Alice;
        Creature creature = null!;
        creature = Hellion(table, a, new EffectDef.ChooseRandomOpponent(Attacks)
        {
            Among = new Only(() =>
            {
                if (creature.Zone == ZoneType.Battlefield)
                {
                    table.Services.Zones.MoveCardTo(creature, ZoneType.Exile);
                    if (returns) table.Services.Zones.MoveCardTo(creature, ZoneType.Battlefield);
                }
                return [table.Bob.Id];
            }),
        });

        await BeginCombat(table, a, creature);

        Assert.False(table.Services.Effects.HasDirectedAttack(creature));
    }

    [Fact]
    public async Task EachExtraCombatChoosesAgainAndNeverCarriesTwo()
    {
        using var table = Table(4);
        var a = table.Alice;
        var creature = Hellion(table, a);
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        var named = new List<int>();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.EndOfCombat) creature.Untap();
            if (step.StepType == StepStateType.DeclareAttackers) named.Add(Named(table, a, creature).Count);
        });
        var attacks = table.Record<CreatureAttacksEvent>();

        await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

        Assert.Equal([1, 1], named);
        Assert.Equal(2, attacks.Count);
    }

    [Fact]
    public async Task EverySeatIsToldWhoWasChosen()
    {
        using var table = Table(4);
        var a = table.Alice;
        var creature = Hellion(table, a);
        var added = table.Record<ContinuousEffectAddedEvent>();

        await BeginCombat(table, a, creature);

        var chosen = Assert.Single(Named(table, a, creature));
        Assert.Equal($"attacks {chosen.Name} this combat if able", Assert.Single(added).Effect.Description);

        var fork = SandboxGame.From(table.Players, new GameRandom(3), _ => new DeterministicBotAgent(),
            cardRepo: table.Services.Cards);
        Assert.Equal($"attacks {chosen.Name} this combat if able",
            Assert.Single(fork.Game.Services.Effects.RegisteredEffects).Description);
    }

    [Fact]
    public async Task AForkNeitherSeesNorAdvancesTheLiveDraw()
    {
        using var reference = Table(4, seed: 7);
        var expected = GameRandomRegistry.ForPublic(reference.Alice).Next(1_000_000);
        using var table = Table(4, seed: 7);
        var a = table.Alice;
        var creature = Hellion(table, a);

        var fork = SandboxGame.From(table.Players, new GameRandom(3), _ => new DeterministicBotAgent(),
            cardRepo: table.Services.Cards);
        var forkA = fork.State.PlayerFor(a);
        await fork.ResumeAsync(PhaseStateType.Combat, forkA, turnNumber: 1, maxTurns: 1);

        Assert.Equal(expected, GameRandomRegistry.ForPublic(a).Next(1_000_000));
    }
}
