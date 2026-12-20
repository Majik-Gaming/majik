using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(DethroneKeywordFamily.FamilyName, FirstAttackMostLifeCombatFamily.FamilyName)]
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class ScourgeOfTheThroneInAGameTests
{
    private const string Scourge = "Scourge of the Throne";
    private static readonly TestSeat Seat = new(Deck: Enumerable.Repeat("Island", 12).ToArray());

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Scourge;

    [Fact]
    [Validates(Scourge, 2)]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Scourge, "Dethrone")]
    public async Task DethroneSurvivesAChangeOfLeaderButTheAdditionalCombatDoesNot()
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var dragon = Dragon(game, game.Alice);
        game.Bob.GainLife(10);
        game.Carol.GainLife(5);
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firings = Firings(game, dragon);
            Assert.Equal(2, firings.Length);
            Assert.Single(firings, firing => firing.KeywordName == "Dethrone");
            Assert.All(firings, firing =>
            {
                Assert.Same(game.Alice, firing.Controller);
                Assert.Same(game.Bob, firing.TriggeringAttack!.Attacked);
            });
            game.Carol.GainLife(10);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Single(attacks);
        Assert.Equal(1, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(6, dragon.GetPower());
        Assert.True(dragon.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Scourge, 1)]
    [Validates(Scourge, 3)]
    public async Task AFirstAttackOnATiedLeaderUntapsAttackingCreaturesAndAddsOnlyCombat(int seats)
    {
        const string commander = "Lathliss, Dragon Queen";
        var seat = Seat with { Commanders = [commander] };
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var dragon = (Creature)game.Place(you, Scourge, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "4RR");
        Assert.True(await game.CastAsync(you, dragon));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
        Assert.Equal(5, dragon.GetPower());
        Assert.Equal(5, dragon.GetToughness());
        Assert.Contains(CardSubtype.Dragon, dragon.GetEffectiveSubtypes());
        Assert.True(dragon.HasEffectiveKeyword("Flying"));
        dragon.ClearSummoningSickness();

        var defender = game.Alice;
        var stunned = game.Place(you, new Creature("Stunned attacker", "", 1, 2));
        var other = game.Place(you, new Creature("Other attacker", "", 1, 2));
        var idle = game.Place(you, new Creature("Idle creature", "", 1, 2));
        var groundBlocker = game.Place(defender, new Creature("Ground blocker", "", 6, 6));
        var steps = game.Record<StepStartedEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();

        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(dragon, defender), new(other, defender), new(stunned, defender)]));
        script.QueueAttackers(new CombatPlan([new(dragon, defender)]));
        var sawSecond = false;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.BeginningOfCombat || game.Services.TurnState.CombatPhasesThisTurn != 2) return;
            sawSecond = true;
            Assert.False(dragon.IsTapped);
            Assert.False(other.IsTapped);
            Assert.True(stunned.IsTapped);
            Assert.True(idle.IsTapped);
            Assert.Equal(0, stunned.Counters.Count(CounterType.Stun));
            defender.GainLife(8);
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            stunned.Counters.Add(CounterType.Stun);
            idle.Tap();
            Assert.False(BlockLegality.CanBlock(groundBlocker, dragon, out var reason));
            Assert.Contains("flying", reason, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(2, Firings(game, dragon).Length);
            return PriorityAction.Pass;
        });

        var life = defender.LifeTotal;
        await game.RunTurnAsync(you);

        Assert.True(sawSecond);
        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Single(steps, e => e.StepType == StepStateType.PostCombatMain);
        Assert.Equal(2, attacks.Count(e => ReferenceEquals(e.Attacker, dragon)));
        Assert.Equal(2, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(life + 8 - 8 - 7, defender.LifeTotal);
    }

    [Theory]
    [InlineData("player")]
    [InlineData("planeswalker")]
    [InlineData("battle")]
    public async Task AnUnqualifiedFirstDeclarationStillUsesTheFirstAttack(string kind)
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var dragon = Dragon(game, game.Alice);
        game.Carol.GainLife(15);
        if (kind == "battle")
        {
            game.Script(game.Alice).QueueChoice(_ => [game.Carol]);
            game.Script(game.Alice).QueueYesNo(false);
        }
        object first = kind switch
        {
            "player" => game.Bob,
            "planeswalker" => game.Place(game.Carol, "Jace Beleren"),
            "battle" => await game.EnterAsync(game.Alice, "Invasion of Gobakhan // Lightshield Array"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var declarations = game.Record<CreatureAttacksEvent>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(dragon, first)]));
        script.QueueAttackers(new CombatPlan([new(dragon, game.Carol)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Empty(Firings(game, dragon));
            if (kind == "player") game.Bob.GainLife(15);
            dragon.Untap();
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, declarations.Count);
        Assert.Same(first, declarations[0].DefendingPlayerOrPlaneswalker);
        Assert.Same(game.Carol, declarations[1].DefendingPlayerOrPlaneswalker);
        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(1, dragon.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task TheAttackingPlayerCanBeTheOnlyLifeLeader()
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var dragon = Dragon(game, game.Alice);
        game.Alice.GainLife(10);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));

        var declarations = game.Record<CreatureAttacksEvent>();
        await game.RunTurnAsync(game.Alice);

        Assert.Single(declarations);
        Assert.Equal(1, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(0, dragon.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ACreaturePutAttackingCanStillHaveItsFirstDeclarationInTheNextCombat()
    {
        using var game = new TestGame(Seat, Seat);
        var dragon = (Creature)game.Place(game.Alice, Scourge, ZoneType.Hand);
        var other = game.Place(game.Alice, new Creature("Declared creature", "", 1, 2));
        game.Bob.GainLife(20);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(other, game.Bob)]));
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        var declarations = game.Record<CreatureAttacksEvent>();
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Services.Zones.MoveCard(dragon, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            game.Game.Combat!.PutAttacking(dragon, AttackTarget.Player(game.Bob));
            dragon.ClearSummoningSickness();
            Assert.True(dragon.IsAttacking());
            Assert.Empty(Firings(game, dragon));
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new Permanent[] { other, dragon }, declarations.Select(e => e.Attacker));
        Assert.Equal(3, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(1, dragon.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AReturnedDragonHasAFreshFirstDeclarationAndTheOldFiringsCannotAffectIt()
    {
        using var game = new TestGame(Seat, Seat);
        var dragon = Dragon(game, game.Alice);
        game.Bob.GainLife(20);
        var original = dragon.Ref;
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        var declarations = game.Record<CreatureAttacksEvent>();
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.All(Firings(game, dragon), firing => Assert.Equal(original, firing.SourceObject));
            game.Leave(dragon, ZoneType.Exile);
            game.Services.Zones.MoveCard(dragon, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            Assert.NotEqual(original, dragon.Ref);
            dragon.ClearSummoningSickness();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, declarations.Count);
        Assert.Equal(3, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(1, dragon.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task ADepartedDragonUsesItsOwnLastAttackAndTheDefendersCurrentLife(
        bool removedFromCombat, bool anotherPlayerTakesTheLead, bool addsCombat)
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var dragon = Dragon(game, game.Alice);
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        other.ClearSummoningSickness();
        game.Bob.GainLife(15);
        var original = dragon.Ref;
        var script = game.Script(game.Alice);
        SandboxGame? fork = null;
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob), new(other, game.Carol)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firings = Firings(game, dragon);
            Assert.Equal(2, firings.Length);
            Assert.All(firings, firing => Assert.Equal(original, firing.SourceObject));
            if (removedFromCombat) dragon.RemoveFromCombat();
            game.Leave(dragon, ZoneType.Exile);
            if (anotherPlayerTakesTheLead) game.Carol.GainLife(20);
            fork = Copy(game.Game);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(addsCombat ? 2 : 1, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(!addsCombat, other.IsTapped);

        Assert.NotNull(fork);
        var child = Copy(fork.Game);
        Assert.True(child.State.IsComplete);
        var copiedOther = (Permanent)child.State.CardMap[other.InstanceId];
        using (child.UncheckedDriver.Open())
            await child.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(!addsCombat, copiedOther.IsTapped);
    }

    [Fact]
    public async Task TheFirstDeclarationBelongsToTheBearerAndItsControllerAtTheTime()
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var original = Dragon(game, game.Alice);
        var copy = (Creature)Assert.Single(TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones));
        var stolen = ControlEffects.Gain(original, game.Carol);
        game.Services.Effects.Register(stolen);
        original.ClearSummoningSickness();
        copy.ClearSummoningSickness();
        game.Alice.GainLife(15);
        game.Script(game.Carol).QueueAttackers(new CombatPlan([new(original, game.Alice), new(copy, game.Alice)]));
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            foreach (var source in new[] { original, copy })
            {
                var firings = Firings(game, source);
                Assert.Equal(2, firings.Length);
                Assert.All(firings, firing =>
                {
                    Assert.Same(game.Carol, firing.Controller);
                    Assert.Equal(source.Ref, firing.SourceObject);
                });
            }
            game.Services.Effects.Unregister(stolen);
            Assert.False(original.IsAttacking());
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Carol);

        Assert.Same(game.Alice, original.Controller);
        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(1, original.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, copy.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingFiringsInNestedForksReadOnlyTheirOwnCombatAndLifeLeader(bool stacked)
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var dragon = Dragon(game, game.Alice);
        game.Bob.GainLife(10);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        SandboxGame? fork = null;
        if (stacked)
        {
            script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                fork = Copy(game.Game);
                return PriorityAction.Pass;
            });
        }
        else
        {
            game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => fork ??= Copy(game.Game));
        }

        await game.RunTurnAsync(game.Alice);

        Assert.NotNull(fork);
        var child = Copy(fork.Game);
        Assert.True(child.State.IsComplete);
        var copiedSource = (Permanent)child.State.CardMap[dragon.InstanceId];
        var firings = stacked
            ? child.Game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            : child.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>();
        Assert.Equal(2, firings.Count());
        Assert.All(firings, firing =>
        {
            Assert.Same(copiedSource, firing.Source);
            Assert.Equal(dragon.Ref, firing.SourceObject);
            Assert.Same(child.Game.Players[0], firing.Controller);
            Assert.Same(child.Game.Players[1], firing.TriggeringAttack!.Attacked);
        });
        Assert.True(copiedSource.IsTapped);
        using (child.UncheckedDriver.Open())
        {
            child.Game.Players[2].GainLife(15);
            await child.UncheckedDriver.PriorityRoundAsync();
        }

        Assert.True(copiedSource.IsTapped);
        Assert.Equal(1, copiedSource.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.False(dragon.IsTapped);
        Assert.Equal(stacked ? 2 : 0, fork.Game.Services.Stack.Count);
        Assert.Equal(stacked ? 0 : 2, fork.Game.Services.Triggers.PendingCount);
    }

    [Fact]
    public async Task TheSameObjectGetsAnotherFirstDeclarationOnANewTurn()
    {
        using var game = new TestGame(Seat, Seat);
        var dragon = Dragon(game, game.Alice);
        game.Bob.GainLife(20);
        var script = game.Script(game.Alice);
        var declarations = game.Record<CreatureAttacksEvent>();
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        script.QueueAttackers(new CombatPlan([]));
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
        var original = dragon.Ref;

        await game.RunTurnAsync(game.Alice, turn: 3);

        Assert.Equal(original, dragon.Ref);
        Assert.Equal(2, declarations.Count);
        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(2, dragon.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyVerifiedOrdinaryOccurrencesCanBeReadBesideAGrantedQuotedCopy(bool ordinaryFirst)
    {
        var catalog = EmbeddedCardRepository.Shared.GetByName(Scourge)!;
        var printed = PrintedLines.Of(catalog)[^1].RecordText;
        var quote = $"Enchanted creature has “Flying\n{printed}\nVigilance.”";
        var fixture = new CardEntity
        {
            Name = "Scope fixture",
            TypeLine = "Creature — Dragon",
            OracleText = ordinaryFirst ? $"{printed}\n{quote}" : $"{quote}\n{printed}",
        };
        var family = new FirstAttackMostLifeCombatFamily();

        Assert.Null(family.Read(fixture, printed));
        var occurrences = PrintedLines.Of(fixture).Where(line => line.RecordText == printed).ToArray();
        Assert.Equal(2, occurrences.Length);
        Assert.NotNull(family.Read(fixture, occurrences[ordinaryFirst ? 0 : 1]));
        Assert.Null(family.Read(fixture, occurrences[ordinaryFirst ? 1 : 0]));
    }

    private static Creature Dragon(TestGame game, Player controller)
    {
        var dragon = (Creature)game.Place(controller, Scourge);
        dragon.ClearSummoningSickness();
        return dragon;
    }

    private static TriggeredAbility[] Firings(TestGame game, Permanent dragon) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Where(firing => ReferenceEquals(firing.Source, dragon)).ToArray();

    private static SandboxGame Copy(Game.Game source) =>
        SandboxGame.From(source.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);
}
