using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackingTokenBatchInAGameTests
{
    [Fact]
    [SecondEffectCase]
    public async Task LaterCombatsCountDistinctAttacksEvenAfterAnOpponentLeaves()
    {
        using var game = Table(4);
        var you = game.Alice;
        game.Place(you, Rite);
        var attacker = Attacker(game);
        var walker = game.Place(game.Bob, new Planeswalker("Fixture Walker", "", 8));
        foreach (var defender in new object[] { walker, game.Bob, game.Bob, game.Carol })
            game.Script(you).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        for (var i = 0; i < 3; i++) game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        var counts = new List<int>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.DeclareBlockers) counts.Add(Tokens(game).Length);
            if (e.StepType != StepStateType.EndOfCombat) return;
            attacker.Untap();
            if (counts.Count == 3) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        });
        for (var i = 0; i < 4; i++)
            game.Script(you).QueueChoice(options => [options.Single(o => ReferenceEquals(o, game.Players[3]))]);

        await game.RunTurnAsync(you);

        Assert.Equal([0, 1, 2, 4], counts);
        Assert.True(game.Bob.HasLost);
        Assert.Equal(12, game.Players[3].LifeTotal);
        Assert.Equal(2, new QuantityDef.OpponentsAttackedThisTurn().For(you));
    }

    [Theory]
    [InlineData(StepStateType.DeclareBlockers, true)]
    [InlineData(StepStateType.EndOfCombat, true)]
    [InlineData(StepStateType.End, false)]
    public async Task AResolvingBatchEntersTappedWhenBlocksOrCombatAreOver(StepStateType step, bool joinsCombat)
    {
        using var game = Table(2);
        var frame = TriggerProductGame.Frame("Whenever you attack", Words);
        var fixture = CardDefinition.Enchantment("Later Token Batch", "")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.YourStep(step), frame.Effect)).Build();
        game.Place(game.Alice, (Card)DefinitionBuild.Build(fixture, game.Alice));
        var attacker = Attacker(game);
        var seen = false;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is not { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } token }) return;
            seen = true;
            Assert.True(token.IsTapped);
            Assert.Equal(joinsCombat, token.IsAttacking());
            Assert.Equal(joinsCombat, token.IsUnblocked());
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.True(seen);
        Assert.Equal(step == StepStateType.DeclareBlockers ? 16 : 18, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ATokenCanAttackABattleProtectedByADifferentOpponent()
    {
        using var game = Table(4);
        var script = game.Script(game.Alice);
        script.QueueChoice(_ => [game.Carol]);
        var battle = (Permanent)await game.EnterAsync(game.Alice, "Invasion of Gobakhan // Lightshield Array");
        await game.ResolveAsync();
        game.Place(game.Alice, Rite);
        script.QueueAttackers(new CombatPlan([new(Attacker(game), game.Bob)]));
        script.QueueChoice(options => [Assert.Single(options, option => option == battle)]);
        AttackTarget? aim = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } token })
                aim = game.Game.Combat?.AttackOf(token)?.Target;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(AttackTarget.Battle(battle, game.Carol), aim);
    }

    // CR 508.4: "attacking that player or a planeswalker they control" names no battle, whoever protects it.
    [Fact]
    public async Task ATokenBoundToAnOpponentCannotAttackTheBattleTheyControl()
    {
        using var game = Table(4);
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        await game.EnterAsync(game.Bob, "Invasion of Gobakhan // Lightshield Array");
        await game.ResolveAsync();
        game.Place(game.Alice, "Adeline, Resplendent Cathar");
        game.Script(game.Alice).QueueChoice(_ => throw new InvalidOperationException("Each token has one defender."));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(Attacker(game), game.Bob)]));
        var aims = new List<AttackTarget>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.DeclareBlockers)
                aims.AddRange(Tokens(game).Select(token => Assert.IsType<Attack>(game.Game.Combat!.AttackOf(token)).Target));
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(game.Players.Skip(1).Select(AttackTarget.Player), aims);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task ReplacementAdjustedBatchEntersAsOneEventAtAnySize(int size)
    {
        using var game = Table(2);
        game.Place(game.Alice, Rite);
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Alice, (intent, _) => intent with { Count = size }));
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(Attacker(game), game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        var entries = moves.Where(move => move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } }).ToArray();
        Assert.Equal(size, entries.Length);
        if (size > 1) Assert.NotNull(Assert.Single(entries.Select(entry => entry.Simultaneous).Distinct()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheEntrantsDoNotPayForAttackAndUseTheBatchAfterReplacement(bool prevent)
    {
        using var game = Table(4);
        game.Place(game.Alice, Rite);
        game.Place(game.Carol, "Propaganda");
        var applications = 0;
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Alice,
            (intent, _) =>
            {
                applications++;
                return intent with { Count = prevent ? 0 : 1 };
            }));
        var choices = 0;
        game.Script(game.Alice).QueueChoice(options =>
        {
            choices++;
            return [options.Single(o => o == game.Carol)];
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(Attacker(game), game.Bob),
            new(Attacker(game), game.Players[3])]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(1, applications);
        Assert.Equal(prevent ? 0 : 1, choices);
        Assert.Equal(prevent ? 20 : 18, game.Carol.LifeTotal);
    }
}
