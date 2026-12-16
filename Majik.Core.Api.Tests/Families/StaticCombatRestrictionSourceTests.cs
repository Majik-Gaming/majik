using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 611.3a, 400.7, 707.2 — whose rule a static combat restriction is, as its source and the creatures it reads change:
/// two sources, a source that returns as a new object, copies of it, control, and the index of plain rules the judge
/// reads (<see cref="ContinuousEffectsService.HasRestriction(Permanent, CombatRestriction)"/>) beside the effects it stands for.
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticCombatRestrictionSourceTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static bool Allowed(TestGame game, Permanent attacker, Permanent blocker) =>
        BlockingPairInAGameTests.Allowed(game, attacker, blocker);

    /// <summary>The index must answer as a scan of every registered effect does.</summary>
    private static void IndexAgrees(ContinuousEffectsService effects, IEnumerable<Player> players)
    {
        foreach (var creature in players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>())
            foreach (var restriction in Enum.GetValues<CombatRestriction>())
            {
                var change = RuleEffects.ChangeFor(restriction);
                var scanned = effects.RegisteredEffects.Any(e => DefinedEffects.RuleOf(e) == change && e.IsLive()
                    && DefinedEffects.PicksAtDeclaration(e, effects, creature));
                Assert.True(scanned == effects.HasRestriction(creature, restriction), $"{creature.Name}: {restriction}");
            }
    }

    private static int PlainRules(ContinuousEffectsService effects) => effects.RegisteredEffects.Count(e =>
        DefinedEffects.RuleOf(e) is RuleChange.CantAttack or RuleChange.CantBlock or RuleChange.CantBeBlocked);

    [Fact]
    public void OneOfTwoSourcesLeavingKeepsTheOther()
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Hill Giant");
        var first = Put(game, game.Alice, "Bedlam");
        var second = Put(game, game.Bob, "Bedlam");
        Assert.False(Allowed(game, attacker, blocker));
        ScenarioKit.Leave(game, first);
        Assert.False(Allowed(game, attacker, blocker));
        ScenarioKit.Leave(game, second);
        Assert.True(Allowed(game, attacker, blocker));
        Assert.Equal(0, PlainRules(game.Services.Effects));
    }

    // CR 400.7: the returned Mentor is a new object, with one rule of its own.
    [Fact]
    public async Task ABlinkedSourceComesBackWithOneRule()
    {
        using var game = new TestGame();
        var mentor = Put(game, game.Alice, "Deepchannel Mentor");
        var merfolk = Put(game, game.Alice, "Merfolk of the Pearl Trident");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        Assert.Equal(1, PlainRules(game.Services.Effects));
        for (var i = 0; i < 2; i++)
        {
            await ScenarioKit.Cast(game, game.Alice, "Cloudshift", "W", mentor);
            await game.ResolveAsync();
            mentor = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Deepchannel Mentor");
            Assert.Equal(1, PlainRules(game.Services.Effects));
            Assert.False(Allowed(game, merfolk, blocker));
        }
        ScenarioKit.Leave(game, mentor);
        Assert.Equal(0, PlainRules(game.Services.Effects));
        Assert.True(Allowed(game, merfolk, blocker));
    }

    // CR 707.2, 109.5: the copy has the rule and reads its own controller; a source that becomes another card loses it.
    [Fact]
    public void CopiesHaveTheRuleOfTheirOwnControllerAndASourceThatCopiesSomethingElseLosesIt()
    {
        using var game = new TestGame(carol: new());
        var effects = game.Services.Effects;
        var mentor = Put(game, game.Alice, "Deepchannel Mentor");
        var mine = Put(game, game.Alice, "Merfolk of the Pearl Trident");
        var copier = Put(game, game.Bob, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Merfolk of the Pearl Trident");
        var blocker = Put(game, game.Carol, "Hill Giant");
        Assert.True(Allowed(game, theirs, blocker));

        var copying = CopyEffects.RegisterCopy(effects, copier, mentor);
        Assert.False(Allowed(game, theirs, blocker));
        Assert.False(Allowed(game, copier, blocker)); // the copy is blue itself
        ScenarioKit.Leave(game, mentor);
        Assert.True(Allowed(game, mine, blocker));
        Assert.False(Allowed(game, theirs, blocker));

        var copied = GameStateCloner.Clone(game.Players);
        Permanent In(Permanent card) => (Permanent)copied.CardMap[card.InstanceId];
        var copiedEffects = In(blocker).ActiveEffects!;
        Assert.False(BlockLegality.CanBlock(In(blocker), In(theirs), out _));
        IndexAgrees(copiedEffects, copied.Players);

        effects.Unregister(copying);
        Assert.True(Allowed(game, theirs, blocker));
        Assert.False(BlockLegality.CanBlock(In(blocker), In(theirs), out _)); // the fork is not the game

        var second = Put(game, game.Alice, "Deepchannel Mentor");
        Assert.False(Allowed(game, mine, blocker));
        var becomes = CopyEffects.RegisterCopy(effects, second, blocker);
        Assert.True(Allowed(game, mine, blocker));
        effects.Unregister(becomes);
        Assert.False(Allowed(game, mine, blocker));
        IndexAgrees(effects, game.Players);
    }

    // CR 109.5, 613.1b: "you" is the source's controller now, "you control" the creature's controller now.
    [Fact]
    public void ControlOfTheSourceAndOfTheCreatureAreBothReadNow()
    {
        using var game = new TestGame(carol: new());
        var effects = game.Services.Effects;
        var mentor = Put(game, game.Alice, "Deepchannel Mentor");
        var merfolk = Put(game, game.Bob, "Merfolk of the Pearl Trident");
        var blocker = Put(game, game.Carol, "Hill Giant");
        Assert.True(Allowed(game, merfolk, blocker));
        var steal = ControlEffects.Gain(merfolk, game.Alice);
        effects.Register(steal);
        Assert.False(Allowed(game, merfolk, blocker));
        effects.Unregister(steal);
        Assert.True(Allowed(game, merfolk, blocker));
        effects.Register(ControlEffects.Gain(mentor, game.Bob));
        Assert.False(Allowed(game, merfolk, blocker));

        var dilophosaurus = Put(game, game.Alice, "Spitting Dilophosaurus");
        CountersService.Add(blocker, Counters.CounterType.MinusOneMinusOne, 1);
        var attacker = Put(game, game.Bob, "Memnite");
        Assert.False(Allowed(game, attacker, blocker));
        effects.Register(ControlEffects.Gain(dilophosaurus, game.Carol)); // the marked creature is now its controller's own
        Assert.True(Allowed(game, attacker, blocker));
    }

    // CR 613.1d, 613.11: the group is read after the layers: a creature joins and leaves the Beasts as its types change.
    [Fact]
    public void ACreatureJoinsAndLeavesTheGroupWithItsTypeAndAllAbilitiesLostStopsTheRule()
    {
        using var game = new TestGame();
        var effects = game.Services.Effects;
        var attacker = Put(game, game.Alice, "Memnite");
        var raptor = Put(game, game.Alice, "Frenetic Raptor");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var changeling = Put(game, game.Bob, "Woodland Changeling");
        Assert.True(Allowed(game, attacker, bears));
        Assert.False(Allowed(game, attacker, changeling)); // CR 702.73a
        var beast = TypeEffects.AddSubtype(bears, CardSubtype.Beast);
        effects.Register(beast);
        Assert.False(Allowed(game, attacker, bears));
        effects.Unregister(beast);
        Assert.True(Allowed(game, attacker, bears));

        effects.Register(beast = TypeEffects.AddSubtype(bears, CardSubtype.Beast));
        var dressDown = Put(game, game.Bob, "Dress Down");
        Assert.True(Allowed(game, attacker, bears));
        ScenarioKit.Leave(game, dressDown);
        Assert.False(Allowed(game, attacker, bears));
        Assert.False(BlockLegality.CanBlock(raptor, bears, out _));
    }

    // CR 303.4, 400.7, 701.3: "enchanted" follows the Aura, not the creature it was first put on.
    [Fact]
    public async Task EnchantedFollowsTheAuraOffTheBattlefieldAndAwayFromABlinkedHost()
    {
        using var game = new TestGame();
        var effects = game.Services.Effects;
        Put(game, game.Alice, "Song of Serenity");
        var attacker = Put(game, game.Alice, "Hill Giant");
        var host = Put(game, game.Bob, "Grizzly Bears");
        var next = Put(game, game.Bob, "Memnite");
        var aura = Put(game, game.Bob, "Rancor");
        aura.AttachTo(host);
        Assert.False(Allowed(game, attacker, host));
        aura.AttachTo(next);
        Assert.True(Allowed(game, attacker, host));
        Assert.False(Allowed(game, attacker, next));
        Assert.True(effects.HasRestriction(next, CombatRestriction.CannotAttack));

        var copied = GameStateCloner.Clone(game.Players);
        var forkAura = (Permanent)copied.CardMap[aura.InstanceId];
        var forkHost = (Permanent)copied.CardMap[host.InstanceId];
        var forkNext = (Permanent)copied.CardMap[next.InstanceId];
        var forkEffects = forkHost.ActiveEffects!;
        Assert.True(forkEffects.HasRestriction(forkNext, CombatRestriction.CannotBlock));
        forkAura.AttachTo(forkHost);
        Assert.False(forkEffects.HasRestriction(forkNext, CombatRestriction.CannotBlock));
        Assert.True(forkEffects.HasRestriction(forkHost, CombatRestriction.CannotBlock));
        Assert.False(Allowed(game, attacker, next));
        Assert.True(Allowed(game, attacker, host));

        await ScenarioKit.Cast(game, game.Bob, "Cloudshift", "W", next);
        await game.ResolveAsync();
        var returned = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Memnite");
        Assert.True(Allowed(game, attacker, returned));
        Assert.NotEqual(ZoneType.Battlefield, aura.Zone); // CR 704.5m
    }

    // The index of plain rules is kept at every place an effect starts, ends or is resumed, and in a copy of a copy.
    [Fact]
    public void TheIndexAgreesWithTheRegisteredEffectsThroughEveryChange()
    {
        var rng = new System.Random(6246);
        string[] sources = ["Bedlam", "Deepchannel Mentor", "Light of Day", "Song of Serenity", "Razorjaw Oni", "Magistrate's Veto"];
        using var game = new TestGame(carol: new());
        var effects = game.Services.Effects;
        var creatures = game.Players.SelectMany(p => new[] { "Grizzly Bears", "Scathe Zombies", "Merfolk of the Pearl Trident" }
            .Select(name => Put(game, p, name))).ToList();
        Put(game, game.Bob, "Rancor").AttachTo(creatures[0]);
        var placed = new List<Permanent>();
        var made = new List<ContinuousEffect>();
        var ended = new List<ContinuousEffect>();
        for (var step = 0; step < 120; step++)
        {
            var creature = creatures[rng.Next(creatures.Count)];
            switch (rng.Next(8))
            {
                case 0 or 1:
                    placed.Add(Put(game, game.Players[rng.Next(3)], sources[rng.Next(sources.Length)]));
                    break;
                case 2 when placed.Count > 0:
                    var gone = placed[rng.Next(placed.Count)];
                    placed.Remove(gone);
                    ScenarioKit.Leave(game, gone);
                    break;
                case 3:
                    made.Add(RuleEffects.Cant((CombatRestriction)rng.Next(3), creature, untilEndOfTurn: rng.Next(2) == 0));
                    effects.Register(made[^1]);
                    break;
                case 4 when made.Count > 0:
                    var dropped = made[rng.Next(made.Count)];
                    made.Remove(dropped);
                    effects.Unregister(dropped);
                    ended.Add(dropped);
                    break;
                case 5 when ended.Count > 0:
                    effects.Resume(ended[^1]);
                    effects.Resume(ended[^1]); // a second time changes nothing
                    made.Add(ended[^1]);
                    ended.RemoveAt(ended.Count - 1);
                    break;
                case 6:
                    effects.ExpireEndOfTurn();
                    made.RemoveAll(e => !effects.RegisteredEffects.Contains(e));
                    break;
                case 7 when placed.Count > 0:
                    made.Add(AbilityEffects.LoseAll(placed[rng.Next(placed.Count)]));
                    effects.Register(made[^1]);
                    break;
            }
            IndexAgrees(effects, game.Players);
            if (step % 20 != 0) continue;
            var copy = GameStateCloner.Clone(GameStateCloner.Clone(game.Players).Players);
            var copied = ((Permanent)copy.CardMap[creature.InstanceId]).ActiveEffects!;
            IndexAgrees(copied, copy.Players);
            Assert.Equal(PlainRules(effects), PlainRules(copied));
            foreach (var each in creatures)
                foreach (var restriction in Enum.GetValues<CombatRestriction>())
                    Assert.Equal(effects.HasRestriction(each, restriction),
                        copied.HasRestriction((Permanent)copy.CardMap[each.InstanceId], restriction));
        }
    }

    // CR 508.2, 509.1b: the counter its own attack trigger puts on a creature forbids that creature's block in the same combat.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheDilophosaurusAttackTriggerStopsABlockInTheSameCombat(bool marksTheBlocker)
    {
        using var game = Majik.Core.Api.Tests.NodePilot.Table.New(deck: ScenarioKit.Library);
        var dilophosaurus = Put(game, game.Alice, "Spitting Dilophosaurus");
        var blocker = Put(game, game.Bob, "Hill Giant");
        dilophosaurus.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dilophosaurus, game.Bob)]));
        game.Script(game.Alice).QueueTargets(marksTheBlocker ? [blocker] : []); // "up to one"
        // Bob's agent may answer only with a legal block: the marked creature's pair is refused by the judge below.
        if (!marksTheBlocker) game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, dilophosaurus)]));
        bool? blocked = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            blocked = game.Game.Combat!.IsBlocking(blocker);
            Assert.Equal(!marksTheBlocker, Allowed(game, dilophosaurus, blocker));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(marksTheBlocker ? 1 : 0, blocker.Counters.Count(Counters.CounterType.MinusOneMinusOne));
        Assert.Equal(!marksTheBlocker, blocked);
        Assert.Equal(marksTheBlocker ? 17 : 20, game.Bob.LifeTotal);
    }

    // CR 508.1c: the attack declaration of a real turn, not only the query.
    [Fact]
    public void ABlackCreatureIsNotAnEligibleAttackerUnderLightOfDay()
    {
        using var game = new TestGame();
        var light = Put(game, game.Bob, "Light of Day");
        var zombies = Put(game, game.Alice, "Scathe Zombies");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        foreach (var creature in new[] { zombies, bears }) creature.ClearSummoningSickness();
        var effects = game.Services.Effects;
        Assert.Equal([bears], CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, effects));
        Assert.Equal("an effect says it can't attack", CombatDeclarationRules.AttackerReason(zombies, game.Alice, effects));
        ScenarioKit.Leave(game, light);
        Assert.Equal([zombies, bears], CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, effects));
    }
}
