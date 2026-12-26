using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticCombatPairInAGameTests
{
    private const string Graaz = "Graaz, Unstoppable Juggernaut";
    private const string GraazLine = "Juggernauts you control can't be blocked by Walls.";

    [Fact]
    public void ThePrintedJuggernautRuleRoundTrips()
    {
        var family = new StaticCombatRestrictionFamily();
        var card = EmbeddedCardRepository.Shared.GetByName(Graaz)!;
        var reading = family.Read(card, GraazLine);
        Assert.NotNull(reading);
        Assert.Equal(GraazLine, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        Assert.Null(new BlockingPairFamily().Read(card, GraazLine));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OnlyTheCurrentJuggernautsAndWallsAreAffected(int seats)
    {
        using var game = Table(seats);
        var source = Put(game, game.Alice, Graaz);
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var opponent = Put(game, game.Bob, "Grizzly Bears");
        var wall = Put(game, game.Bob, "Wall of Stone");
        var bear = Put(game, game.Bob, "Grizzly Bears");
        var defendingBear = Put(game, game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects;
        effects.Register(TypeEffects.AddSubtype(opponent, CardSubtype.Juggernaut));
        effects.Register(TypeEffects.AddSubtype(defendingBear, CardSubtype.Wall));

        effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(attacker));
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, wall));
        effects.Register(TypeEffects.AddSubtype(attacker, CardSubtype.Juggernaut));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, wall));
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, bear));
        Assert.True(BlockingPairInAGameTests.Allowed(game, opponent, defendingBear));

        effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(wall));
        effects.Register(TypeEffects.AddSubtype(bear, CardSubtype.Wall));
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, wall));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, bear));

        effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, bear));
        Assert.False(BlockingPairInAGameTests.Allowed(game, opponent, defendingBear));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ABlockMadeUnderChangedControlStandsWhenTheRuleReturns(int seats, bool removeSource)
    {
        using var game = Table(seats);
        var source = Put(game, game.Alice, Graaz);
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var wall = Put(game, game.Bob, "Wall of Stone");
        var effects = game.Services.Effects;
        effects.Register(TypeEffects.AddSubtype(attacker, CardSubtype.Juggernaut));
        attacker.ClearSummoningSickness();
        var transfer = ControlEffects.Gain(source, game.Bob);
        // CR 508.1a, 508.1d. Graaz stays on the battlefield while only the other Juggernaut can attack.
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            source.Tap();
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, wall));
            effects.Register(transfer);
            Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, wall));
            return PriorityAction.Pass;
        });
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(wall, attacker)]));
        var checkedBlock = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(game.Game.Combat!.IsBlocking(wall));
            effects.Unregister(transfer);
            Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, wall));
            Assert.True(game.Game.Combat.IsBlocking(wall));
            if (removeSource) ScenarioKit.Leave(game, source);
            else effects.Register(AbilityEffects.LoseAll(source));
            Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, wall));
            Assert.True(game.Game.Combat.IsBlocking(wall));
            checkedBlock = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        Assert.True(checkedBlock);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    public void ACopyAndItsForkReadTheirOwnSources()
    {
        using var game = Table(4);
        var original = Put(game, game.Alice, Graaz);
        var copy = Put(game, game.Bob, "Grizzly Bears");
        var attacking = Put(game, game.Bob, "Grizzly Bears");
        var wall = Put(game, game.Carol, "Wall of Stone");
        game.Services.Effects.Register(TypeEffects.AddSubtype(attacking, CardSubtype.Juggernaut));
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        ScenarioKit.Leave(game, original);
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacking, wall));

        var clone = GameStateCloner.Clone(game.Players);
        var fork = GameStateCloner.Clone(clone.Players);
        Permanent In(ClonedGame state, Permanent card) => (Permanent)state.CardMap[card.InstanceId];
        Assert.False(BlockLegality.CanBlock(In(clone, wall), In(clone, attacking), out _));
        Assert.False(BlockLegality.CanBlock(In(fork, wall), In(fork, attacking), out _));
        var forkSource = In(fork, copy);
        forkSource.ActiveEffects!.Register(AbilityEffects.LoseAll(forkSource));
        Assert.True(BlockLegality.CanBlock(In(fork, wall), In(fork, attacking), out _));
        Assert.False(BlockLegality.CanBlock(In(clone, wall), In(clone, attacking), out _));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacking, wall));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoRulesAgreeWithTheBotsAndTheDeclarationJudge(int seats)
    {
        using var game = Table(seats);
        var sliverRule = Put(game, game.Alice, "Shifting Sliver");
        var bower = Put(game, game.Alice, "Bower Passage");
        var attacker = Put(game, game.Alice, "Hill Giant");
        var flier = Put(game, game.Bob, "Serra Angel");
        var bear = Put(game, game.Bob, "Grizzly Bears");
        var grounded = Put(game, game.Bob, "Memnite");
        var effects = game.Services.Effects;
        effects.Register(TypeEffects.AddSubtype(attacker, CardSubtype.Sliver));
        effects.Register(TypeEffects.AddSubtype(flier, CardSubtype.Sliver));
        effects.Register(TypeEffects.AddSubtype(grounded, CardSubtype.Sliver));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, flier));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, bear));
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, grounded));
        grounded.Tap();
        var noBlock = BlockingRestrictionInAGameTests.Request(game, game.Bob, attacker);
        Assert.Empty(noBlock.Default.Blockers);
        Assert.Null(noBlock.Check(noBlock.Default));
        grounded.Untap();

        var hostile = new BlockPlan([new(flier, attacker), new(grounded, attacker)]);
        var request = BlockingRestrictionInAGameTests.Request(game, game.Bob, attacker);
        Assert.NotNull(request.Check(hostile));
        Assert.Same(grounded, Assert.Single(request.Repair(hostile).Blockers).Blocker);
        var lure = AbilityEffects.Grant(attacker, "MustBeBlockedByAllAble");
        effects.Register(lure);
        effects.Register(AbilityEffects.Grant(sliverRule, "Defender"));
        foreach (var other in game.Players.Skip(2))
        {
            var guard = Put(game, other, "Colossal Dreadmaw");
            effects.Register(TypeEffects.AddSubtype(guard, CardSubtype.Sliver));
        }
        attacker.ClearSummoningSickness();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "attacker", seed: 126));
        game.SetAgent(game.Bob, BotSeat.Create(game.Bob, "defender", seed: 126));
        var attacks = game.Record<CreatureAttacksEvent>();
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Alice);
        var actualAttack = Assert.Single(attacks);
        Assert.Same(attacker, actualAttack.Attacker);
        Assert.Same(game.Bob, actualAttack.DefendingPlayer);
        Assert.Same(grounded, Assert.Single(blocks).Blocker);

        effects.Unregister(lure);
        ScenarioKit.Leave(game, bower);
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, flier));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, bear));
        ScenarioKit.Leave(game, sliverRule);
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, bear));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChampionsEntryTriggerMovesItsOwnBlockerThreshold(int seats)
    {
        using var game = Table(seats);
        var champion = Put(game, game.Alice, "Champion of Lambholt");
        var attacker = Put(game, game.Alice, "Hill Giant");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, blocker));

        // CR 603.2, 509.1b. A matching entry makes equality at power 2; an opponent's entry changes nothing.
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(1, champion.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, blocker));
        await game.EnterAsync(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(1, champion.Counters.Count(CounterType.PlusOnePlusOne));
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(2, champion.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, blocker));
    }

    // CR 707.2, 509.1b: the attachment is chosen for the copy. Its rule survives the original leaving.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHelmCopyRestrictsOnlyItsOwnBearer(bool token)
    {
        using var game = Table(2);
        var original = Put(game, game.Alice, "Prowler's Helm");
        var originalBearer = Put(game, game.Alice, "Grizzly Bears");
        var copyBearer = Put(game, game.Alice, "Hill Giant");
        var bear = Put(game, game.Bob, "Grizzly Bears");
        var wall = Put(game, game.Bob, "Wall of Stone");
        original.AttachTo(originalBearer);
        Assert.False(BlockingPairInAGameTests.Allowed(game, originalBearer, bear));
        Assert.True(BlockingPairInAGameTests.Allowed(game, originalBearer, wall));

        Permanent copy;
        if (token)
            copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));
        else
        {
            copy = Put(game, game.Alice, "Memnite");
            CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        }
        Assert.Null(copy.AttachedTo);
        Assert.True(BlockingPairInAGameTests.Allowed(game, copyBearer, bear));
        copy.AttachTo(copyBearer);
        ScenarioKit.Leave(game, original);
        Assert.True(BlockingPairInAGameTests.Allowed(game, originalBearer, bear));
        Assert.False(BlockingPairInAGameTests.Allowed(game, copyBearer, bear));
        Assert.True(BlockingPairInAGameTests.Allowed(game, copyBearer, wall));

        copyBearer.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(copyBearer, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(wall, copyBearer)]));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Alice);
        Assert.Same(wall, Assert.Single(blocks).Blocker);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Permanent Put(TestGame game, Majik.Core.Players.Player at, string card) =>
        (Permanent)game.Place(at, card);
}
