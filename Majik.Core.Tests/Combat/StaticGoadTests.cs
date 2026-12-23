using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using RulesGame = Majik.Core.Game.Game;
using Xunit;

namespace Majik.Core.Tests.Combat;

public sealed partial class GoadTests
{
    [Fact]
    public async Task AttachedRulesFollowTheHostAndControllerAndCombineBySeat()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Game.PlayersAsSetUp[3]);
        var first = Ready(table, a);
        var second = Ready(table, a);
        var aura = (Permanent)table.Place(b, "Rancor");
        var equipment = (Permanent)table.Place(b, "Bonesplitter");
        aura.AttachTo(first);
        equipment.AttachTo(first);
        var effects = table.Services.Effects;
        GiveStaticGoad(table, aura, Selector.AttachedTo);
        GiveStaticGoad(table, equipment, Selector.AttachedTo);
        var judge = Request(table.Game, a, first, second);

        Assert.Equal(2, judge.RequirementsObeyed(first, d));
        Assert.Equal(1, judge.RequirementsObeyed(first, b));
        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
        aura.AttachTo(second);
        Assert.Equal(2, judge.RequirementsObeyed(first, d));
        Assert.Equal(2, judge.RequirementsObeyed(second, d));
        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
        aura.AttachTo(first);
        equipment.ChangeController(c);
        Assert.Equal(4, judge.RequirementsObeyed(first, d));
        Assert.Equal(3, judge.RequirementsObeyed(first, b));
        Assert.Equal(4, table.Services.AttackRestrictions.RequirementCount);

        aura.AttachTo(second);
        Assert.Equal(2, judge.RequirementsObeyed(first, d));
        Assert.Equal(2, judge.RequirementsObeyed(second, d));
        var suppression = AbilityEffects.LoseAll(equipment);
        effects.Register(suppression);
        Assert.Equal(0, judge.RequirementsObeyed(first, d));
        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
        effects.Unregister(suppression);
        Assert.Equal(2, judge.RequirementsObeyed(first, d));

        table.Services.Zones.MoveCardTo(equipment, ZoneType.Exile);
        Assert.Equal(0, judge.RequirementsObeyed(first, d));
        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
        Assert.NotNull(judge.Check(CombatPlan.None));
        OnlyAttack(judge.Repair(CombatPlan.None), second, c);
        await Fight(table, second, c);

        table.Services.Zones.MoveCardTo(equipment, ZoneType.Battlefield);
        equipment.AttachTo(first);
        Assert.Equal(2, judge.RequirementsObeyed(first, d));
        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
    }

    [Fact]
    public async Task StaticGoadReadsLayeredPowerAndForksWithItsOwnController()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var victim = Ready(table, a);
        var alternative = Ready(table, a);
        var source = StaticSource(table, b, ObjectFilter.OpponentControls & ObjectFilter.PowerLessThanSource);
        var judge = Request(table.Game, a, victim, alternative);
        Assert.Equal(4, judge.RequirementsToObey);

        victim.Counters.Add(CounterType.PlusOnePlusOne);
        Assert.Equal(0, judge.RequirementsObeyed(victim, c));
        Assert.Equal(2, judge.RequirementsToObey);

        var fork = SandboxGame.From(table.Players, new Majik.Core.Random.GameRandom(1),
            _ => new DeterministicBotAgent(), cardRepo: table.Services.Cards);
        var forkSource = (Permanent)fork.State.CardMap[source.InstanceId];
        var forkCreature = (Permanent)fork.State.CardMap[alternative.InstanceId];
        var (forkA, forkB, forkC) = (fork.State.PlayerFor(a), fork.State.PlayerFor(b), fork.State.PlayerFor(c));
        var forkJudge = Request(fork.Game, forkA, forkCreature);
        Assert.Equal(2, forkJudge.RequirementsObeyed(forkCreature, forkC));
        forkSource.ChangeController(forkC);
        Assert.Equal(2, forkJudge.RequirementsObeyed(forkCreature, forkB));
        forkSource.ChangeController(forkA);
        Assert.Equal(0, forkJudge.RequirementsToObey);
        Assert.Equal(0, fork.Game.Services.AttackRestrictions.RequirementCount);
        Assert.Equal(2, judge.RequirementsObeyed(alternative, c));
        await Fight(table, alternative, c);
    }

    [Fact]
    public async Task RemovalCountsStaticAndResolvedCreaturesOnceAndLeavesLiveRulesApplicable()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Game.PlayersAsSetUp[3]);
        var source = Ready(table, b);
        var both = Ready(table, a);
        var staticOnly = Ready(table, a);
        var neither = Ready(table, a);
        var equipment = (Permanent)table.Place(c, "Bonesplitter");
        equipment.AttachTo(staticOnly);
        Assert.True(table.Game.Goad(d, both));
        Assert.True(table.Game.Goad(c, both));
        GiveStaticGoad(table, equipment, Selector.AttachedTo);
        var judge = Request(table.Game, a, both, staticOnly, neither);
        Assert.Equal(6, judge.RequirementsToObey);

        var removal = Instruction(source, Effect.WithContext("count and remove goad", context =>
            Assert.Equal(new Permanent[] { both, staticOnly },
                GoadEffect.RemoveResolved(context, [both, neither, staticOnly, staticOnly, both]))));
        table.SetTurn(b);
        Assert.True(await table.ActivateAsync(b, removal));
        await table.ResolveAsync();

        Assert.Equal(0, judge.RequirementsObeyed(both, b));
        Assert.Equal(2, judge.RequirementsObeyed(staticOnly, b));
        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
        await Fight(table, staticOnly, b);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task DeathObserversReadGoadBeforeTheSourceAndItsCreaturesLeaveTogether(int count, bool replace)
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var source = StaticSource(table, b, ObjectFilter.OpponentControls);
        var victims = Enumerable.Range(0, count).Select(_ => Ready(table, a)).ToArray();
        var ungoaded = table.Place(b, new Artifact("Test artifact", ""));

        var deaths = 0;
        var batches = 0;
        var single = 0;
        var attackers = table.Record<CreatureAttacksEvent>();
        var observed = table.Record<CardMovedEvent>();
        var watched = victims[^1];
        var deathsOfGoaded = Triggers.OnLeavesBattlefield(static (move, _) =>
            move.ToZone == ZoneType.Graveyard && move.LkiGoaders != 0
            && move.DepartedCard is Permanent attacker && attacker.IsAttacking());
        Observe(deathsOfGoaded, Effect.WithContext("observe each death", _ => deaths++));
        Observe(new BatchedTriggerCondition(deathsOfGoaded), Effect.WithContext("observe one or more deaths", _ => batches++));
        Observe(Triggers.OnLeavesBattlefield((move, _) =>
            ReferenceEquals(move.DepartedCard, watched) && move.ToZone == ZoneType.Graveyard && move.LkiGoaders != 0),
            Effect.WithContext("observe one creature", _ => single++));

        var replacements = table.Services.Replacements;
        var replacementCount = replacements.Count;
        if (replace)
        {
            bool WouldDie(ZoneMoveIntent move) => victims.Contains(move.Card)
                && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard;
            replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => WouldDie(move),
                (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true, tag: "Exile the first creature instead"));
            replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => WouldDie(move) && ReferenceEquals(move.Card, victims[0]),
                (move, _) => move with { ToZone = ZoneType.Hand }, tag: "Return the first creature instead"));
            table.Script(a).QueueReplacementOrder(0);
        }

        Observe(new EventTriggerCondition<AttackersDeclaredEvent>((e, _) =>
                victims.Count(attacker => e.Combat.IsAttacking(attacker) && RulesGame.GoadersOf(attacker) != 0) == count),
            new Effect("sacrifice together", async context => await EachPlayer.SacrificeAsync(context,
                new[] { source }.Concat(victims).Append(ungoaded).Select(card => new Answered<ICard?>(card.Controller!, card)))));
        var judge = Request(table.Game, a, victims);
        Assert.Equal(2 * count, judge.RequirementsToObey);
        Assert.NotNull(judge.Check(CombatPlan.None));
        var plan = judge.Repair(CombatPlan.None);
        Assert.Null(judge.Check(plan));
        table.Script(a).QueueAttackers(plan);
        await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

        Assert.Equal(count, attackers.Count);
        Assert.All(attackers, attack => Assert.Same(c, attack.DefendingPlayer));
        Assert.Equal(count - (replace ? 1 : 0), deaths);
        Assert.Equal(1, batches);
        Assert.Equal(1, single);
        Assert.Equal(replacementCount + (replace ? 1 : 0), replacements.Count);
        Assert.Equal(replace ? 1 : 0, table.Script(a).ReplacementOrdersAsked.Count);
        Assert.Equal(replace ? ZoneType.Exile : ZoneType.Graveyard, victims[0].Zone);
        Assert.All(observed.Where(move => victims.Contains(move.Card)), move => Assert.NotEqual(0u, move.LkiGoaders));
        Assert.Equal(0, table.Services.AttackRestrictions.RequirementCount);

        void Observe(ITriggerCondition condition, IEffect effect)
        {
            var ability = new TriggeredAbility(source, b, condition, effects: [effect]);
            source.AddAbility(ability);
            table.Services.Triggers.RegisterTriggeredAbility(ability);
        }
    }

    private static Permanent StaticSource(TestGame table, Player controller, ObjectFilter filter)
    {
        var definition = CardDefinition.Creature("Test source", "{1}", 3, 3)
            .WithAbility(RuleEffects.StaticGoad(Selector.Permanents(filter))).Build();
        return table.Place(controller, (Permanent)DefinitionBuild.Build(definition, controller));
    }

    private static void GiveStaticGoad(TestGame table, Permanent source, Selector selector) =>
        RuleEffects.StaticGoad(selector).Materialize(
            new FrameBuildContext(source, faceOrdinal: 0, effects: table.Services.Effects));
}
