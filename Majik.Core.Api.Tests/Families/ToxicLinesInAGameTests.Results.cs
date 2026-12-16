using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Which damage gives toxic poison, and which instances a creature has (CR 120.3, 510, 613, 702.164).</summary>
public sealed partial class ToxicLinesInAGameTests
{
    /// <summary>CR 120.3f–g, 702.19b: lifelink counts both assignments, toxic only the hit on the player.</summary>
    [Fact]
    public async Task TramplePoisonsOnceAndLifelinkCountsAllDamage()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Tyrranax Atrocity");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Trample"));
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Lifelink"));

        var combat = await KeywordLines.Fight(game, game.Alice, [source], (blocker, source));

        combat.DealtBy(source, blocker).Should().Be(2);
        combat.DealtBy(source, game.Bob).Should().Be(2);
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((24, 18, 3));
    }

    /// <summary>CR 506.4, 510.4, 613.1f: the second step uses the attacker and abilities still present.</summary>
    [Theory]
    [InlineData(true, 19)]
    [InlineData(false, 18)]
    public async Task LosingToxicOrLeavingBetweenDamageStepsStopsTheSecondPoison(bool leaves, int life)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Jawbone Duelist");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((19, 1));
            if (leaves) ScenarioKit.Leave(game, source, ZoneType.Exile);
            else game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(source, "Toxic"));
            return PriorityAction.Pass;
        });

        await KeywordLines.Fight(game, game.Alice, [source]);

        (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((life, 1));
    }

    [Fact]
    public async Task APumpChangesTheDamageAndNotThePoison()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        game.Services.Effects.Register(PtEffects.BecomesPt(source, 6, 6));

        await KeywordLines.Fight(game, game.Alice, [source]);

        (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((14, 2));
    }

    [Fact]
    public async Task ABlockedAttackerAndOneThatHitsAPlaneswalkerPoisonNobody()
    {
        using var blocked = NewGame();
        var source = (Permanent)blocked.Place(blocked.Alice, "Branchblight Stalker");
        var wall = (Permanent)blocked.Place(blocked.Bob, "Hover Barrier");
        var combat = await KeywordLines.Fight(blocked, blocked.Alice, [source], (wall, source));
        combat.DealtBy(source, wall).Should().BePositive();
        blocked.Game.Players.Should().OnlyContain(p => p.PoisonCounters == 0);

        using var walked = NewGame();
        var other = (Permanent)walked.Place(walked.Alice, "Branchblight Stalker");
        var walker = walked.Place(walked.Bob, new Planeswalker("Walker", "{3}", 5));
        walked.Script(walked.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(other, walker)]));
        await walked.RunTurnAsync(walked.Alice);
        walker.Counters.Count(Majik.Core.Counters.CounterType.Loyalty).Should().Be(2);
        walked.Game.Players.Should().OnlyContain(p => p.PoisonCounters == 0);
    }

    /// <summary>CR 701.12, 702.164c: damage a fight deals is not combat damage, and goes to creatures.</summary>
    [Fact]
    public async Task AFightPoisonsNobody()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);

        await ScenarioKit.Cast(game, game.Alice, "Prey Upon", "G", source, bears);
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Game.Players.Should().OnlyContain(p => p.PoisonCounters == 0);
    }

    /// <summary>CR 615, 702.164c: damage prevented entirely gives no poison; any damage left gives all of it.</summary>
    [Theory]
    [InlineData(3, 20, 0)]
    [InlineData(2, 19, 2)]
    public async Task PreventionTakesThePoisonOnlyWithAllTheDamage(int prevented, int life, int poison)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        game.Services.Replacements.Register(new Shield(prevented));

        await KeywordLines.Fight(game, game.Alice, [source]);

        (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((life, poison));
    }

    /// <summary>CR 120.3a, 120.3b, 120.3g: infect makes the damage poison and toxic adds its number.</summary>
    [Fact]
    public async Task InfectAndToxicGiveTheDamageAndTheNumberAsPoisonAndNoLifeLoss()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Infect"));

        await KeywordLines.Fight(game, game.Alice, [source]);

        (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((20, 5));
    }

    /// <summary>CR 702.164b: every instance counts, equal numbers and equal spellings too.</summary>
    [Theory]
    [InlineData("Grizzly Bears", "Toxic", 1, 2, 2)]
    [InlineData("Branchblight Stalker", "Toxic", 2, 2, 6)]
    [InlineData("Branchblight Stalker", "toxic", 2, 1, 4)]
    [InlineData("Pestilent Syphoner", "Toxic", 1, 1, 2)]
    public async Task EveryGrantedInstanceAddsToThePrintedOnes(string name, string spelled, int value, int grants, int total)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, name);
        for (var i = 0; i < grants; i++) Grant(game, source, spelled, value);
        CombatAbilities.GetToxic(source).Should().Be(total);

        await KeywordLines.Fight(game, game.Alice, [source]);

        game.Bob.PoisonCounters.Should().Be(total);
    }

    /// <summary>CR 613.1f, 613.7: lost instances are gone, and a later grant gives its own number only.</summary>
    [Theory]
    [InlineData(null, 0)]
    [InlineData(1, 1)]
    public async Task AfterLosingToxicOnlyALaterGrantCounts(int? regained, int total)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        Grant(game, source, "Toxic", 1);
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(source, "Toxic"));
        if (regained is { } value) Grant(game, source, "Toxic", value);

        CombatAbilities.GetToxic(source).Should().Be(total);
        await KeywordLines.Fight(game, game.Alice, [source]);

        (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((17, total));
    }

    /// <summary>CR 707.2: a copy has the copied instances; grants add to them; losing all abilities leaves none.</summary>
    [Fact]
    public async Task ACopyHasTheCopiedNumberAndItsOwnGrants()
    {
        using var game = NewGame();
        var copy = (Permanent)game.Place(game.Alice, "Pestilent Syphoner");
        var original = (Permanent)game.Place(game.Bob, "Tyrranax Atrocity");
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        CombatAbilities.GetToxic(copy).Should().Be(3);
        Grant(game, copy, "Toxic", 3);
        CombatAbilities.GetToxic(copy).Should().Be(6);
        game.Services.Effects.Register(AbilityEffects.LoseAll(copy));
        CombatAbilities.GetToxic(copy).Should().Be(0);

        await KeywordLines.Fight(game, game.Alice, [copy]);

        game.Bob.PoisonCounters.Should().Be(0);
    }

    [Fact]
    public async Task ATokenCopyPoisonsByTheCopiedNumberOnce()
    {
        using var game = NewGame();
        var original = (Permanent)game.Place(game.Bob, "Tyrranax Atrocity");
        Grant(game, original, "Toxic", 3);
        CombatAbilities.GetToxic(original).Should().Be(6);
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateCopies(original, game.Alice).Single();
        CombatAbilities.GetToxic(token).Should().Be(3);
        token.ClearSummoningSickness();

        await KeywordLines.Fight(game, game.Alice, [token]);

        game.Bob.PoisonCounters.Should().Be(3);
    }

    /// <summary>CR 400.7, 506.4: an attacker that left and returned is a new object that is not attacking.</summary>
    [Fact]
    public async Task ABlinkedAttackerDealsNothing()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Branchblight Stalker");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            ScenarioKit.Leave(game, source, ZoneType.Exile);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
            return PriorityAction.Pass;
        });

        await KeywordLines.Fight(game, game.Alice, [source]);

        source.Zone.Should().Be(ZoneType.Battlefield);
        (game.Bob.LifeTotal, game.Bob.PoisonCounters).Should().Be((20, 0));
    }

    /// <summary>CR 120.3g, 614.1a: the current controller puts the counters, so the effects on that player apply.</summary>
    [Fact]
    public async Task APoisonDoublerOfTheCurrentControllerAppliesAtThreeSeats()
    {
        using var game = NewGame(threeSeats: true);
        var source = ScenarioKit.Steal(game, game.Alice, game.Carol, "Branchblight Stalker");
        game.Place(game.Carol, "Vorinclex, Monstrous Raider");
        source.ClearSummoningSickness();

        await KeywordLines.Fight(game, game.Carol, game.Bob, [source]);

        (game.Bob.PoisonCounters, game.Alice.PoisonCounters).Should().Be((4, 0));
    }

    /// <summary>
    /// CR 616.1, 704.5c: two attackers hit two players at nine poison at once. One Vorinclex doubles what its
    /// controller puts and the other halves it, so each poisoned player orders them for their own counter, and only a
    /// player who reaches ten loses.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    public async Task OnlyThePlayerWhoReachesTenPoisonLoses(int bobPicks, int carolPicks)
    {
        using var game = NewGame(threeSeats: true);
        var atBob = (Permanent)game.Place(game.Alice, "Pestilent Syphoner");
        var atCarol = (Permanent)game.Place(game.Alice, "Bilious Skulldweller");
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        game.Place(game.Bob, "Vorinclex, Monstrous Raider");
        using (game.Game.EnterScope())
        {
            game.Bob.AddPoisonCounters(9, byEffect: false);
            game.Carol.AddPoisonCounters(9, byEffect: false);
        }
        game.Script(game.Bob).QueueReplacementOrder(bobPicks);
        game.Script(game.Carol).QueueReplacementOrder(carolPicks);
        var atDamage = new List<(int Bob, int Carol, bool BobLost, bool CarolLost)>();
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
            atDamage.Add((game.Bob.PoisonCounters, game.Carol.PoisonCounters, game.Bob.HasLost, game.Carol.HasLost)));
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(atBob, game.Bob), new AttackerDeclaration(atCarol, game.Carol)]));

        await game.RunTurnAsync(game.Alice);

        // Each order offered says what it gives: doubled first is one counter, halved first is none.
        int Expected(Player player, int pick)
        {
            var orders = game.Script(player).ReplacementOrdersAsked.Should().ContainSingle().Subject;
            orders.Should().HaveCount(2);
            orders.Should().ContainSingle(o => o.Contains($"{player.Name} gets 0 Poison", StringComparison.Ordinal));
            orders.Should().ContainSingle(o => o.Contains($"{player.Name} gets 1 Poison", StringComparison.Ordinal));
            return orders[pick].Contains("gets 1 Poison", StringComparison.Ordinal) ? 10 : 9;
        }
        var bob = Expected(game.Bob, bobPicks);
        var carol = Expected(game.Carol, carolPicks);
        atDamage.Should().HaveCount(2);
        atDamage[^1].Should().Be((bob, carol, false, false), "no state-based action is checked between the damage");
        (game.Bob.PoisonCounters, game.Carol.PoisonCounters).Should().Be((bob, carol));
        (game.Bob.HasLost, game.Carol.HasLost).Should().Be((bob == 10, carol == 10));
        game.Alice.HasLost.Should().BeFalse();
        game.Bob.PoisonCounters.Should().BeInRange(9, 10);
        game.Carol.PoisonCounters.Should().BeInRange(9, 10);
    }

    private static void Grant(TestGame game, Permanent creature, string keyword, int value)
    {
        using var scope = game.Game.EnterScope();
        var effect = AbilityEffects.Gains(creature, GrantedAbility.Keyword(keyword, value), untilEndOfTurn: false);
        game.Services.Effects.Register(effect);
        effect.Sync();
    }

    /// <summary>CR 615.1 — a prevention shield for part or all of the damage.</summary>
    private sealed class Shield(int amount) : IReplacementEffect<DamageIntent>
    {
        public bool OneShot => true;
        public object? Tag => null;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => intent.TargetPlayer is not null;
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) =>
            intent.Amount > amount ? intent with { Amount = intent.Amount - amount } : null;
    }
}
