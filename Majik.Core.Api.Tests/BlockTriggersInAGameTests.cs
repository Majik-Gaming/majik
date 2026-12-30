using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5011 — the block triggers: "attacks or blocks" (CR 508.3a, 509.3a),
/// "blocks a creature" (509.3b), "becomes blocked" (509.3c) and "blocks or
/// becomes blocked by a creature" (509.3b, 509.3d), each a firing that names its
/// own creature (CR 113.7a, 400.7).
/// </summary>
public sealed class BlockTriggersInAGameTests
{
    private const StepStateType Blocks = StepStateType.DeclareBlockers;
    private const StepStateType Damage = StepStateType.CombatDamage;
    private const StepStateType EndOfCombat = StepStateType.EndOfCombat;

    private static TestGame NewGame(int seats = 3)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seats >= 3 ? seat : null, dave: seats >= 4 ? seat : null);
    }

    private static Creature Body(TestGame game, Player player, string name, int power, int toughness) =>
        game.Place(player, new Creature(name, "{1}", power, toughness));

    private static Permanent Real(TestGame game, Player player, string name) =>
        game.Place(player, Build(game, player, name));

    // The Architect is the back face of a Saga: it is built as the Saga builds it.
    private static Permanent Build(TestGame game, Player player, string name)
    {
        using (game.Game.EnterScope())
            return name == ArchitectOfRestorationFactory.CardName
                ? ArchitectOfRestorationFactory.Create(player)
                : (Permanent)game.Game.CreateCard(player, name);
    }

    private static void Attack(TestGame game, Player attacker, params (Permanent Creature, Player Defender)[] attacks) =>
        game.Script(attacker).QueueAttackers(new CombatPlan(
            attacks.Select(a => new AttackerDeclaration(a.Creature, a.Defender)).ToArray()));

    private static void Block(TestGame game, Player defender, params (Permanent Blocker, Permanent Attacker)[] blocks) =>
        game.Script(defender).QueueBlockers(new BlockPlan(
            blocks.Select(b => new BlockerDeclaration(b.Blocker, b.Attacker)).ToArray()));

    private static void AtPriority(TestGame game, Player player, StepStateType step, Action action) =>
        game.Script(player).QueuePriorityAt(step, _ =>
        {
            action();
            return PriorityAction.Pass;
        });

    private static TriggeredAbility[] Stacked(TestGame game, Permanent source) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => ReferenceEquals(t.Source, source)).ToArray();

    private static void Blink(TestGame game, Permanent creature)
    {
        var owner = creature.Owner!;
        game.Services.Zones.MoveCard(creature, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield, owner);
    }

    private static void ExtraCombat(TestGame game)
    {
        using (game.Game.EnterScope()) Majik.Core.Game.AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
    }

    private static int Tokens(TestGame game, Player player, string name) =>
        player.Zones.Battlefield.GetCards().Count(c => c.Name == name);

    private static List<TriggeredAbility> ResolvedFrom(TestGame game, Permanent source)
    {
        var resolved = new List<TriggeredAbility>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility ability && ReferenceEquals(ability.Source, source))
                resolved.Add(ability);
        });
        return resolved;
    }

    /// <summary>Alice's Tale's End, cast at her declare blockers priority on the
    /// ability of <paramref name="source"/> that names <paramref name="named"/>.</summary>
    private static Card CounterAt(TestGame game, StepStateType step, Permanent source, Permanent? named = null)
    {
        var counterspell = game.Place(game.Alice, "Tale's End", ZoneType.Hand);
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Plains");
        var script = game.Script(game.Alice);
        script.QueueFromHand(cards => cards.First(card => card != counterspell));
        script.QueuePriorityAt(step, _ =>
        {
            var firing = Stacked(game, source)
                .SingleOrDefault(t => named is null || ReferenceEquals(t.TriggeringObject?.Card, named));
            if (firing == null) return PriorityAction.Pass;
            script.QueueTargets([firing]);
            return new PriorityAction.CastSpell(counterspell, [firing]);
        });
        return counterspell;
    }

    // ── CR 509.3b: "blocks a creature" fires once for each attacker ──────

    [Theory] // CR 400.7, 603.10 — a returned source cannot match its former object's pair.
    [InlineData("Gorgon Recluse", true)]
    [InlineData("Gorgon Recluse", false)]
    [InlineData("Wall of Frost", false)]
    public void ABlockOccurrenceDoesNotBelongToANewObject(string name, bool attacking)
    {
        using var game = NewGame();
        var source = Real(game, game.Alice, name);
        var other = Body(game, game.Bob, "Other", 1, 3);
        var pair = attacking ? new AttackerBlockedByCreature(source, other, false)
            : new AttackerBlockedByCreature(other, source, false);

        Blink(game, source);

        source.Abilities.OfType<TriggeredAbility>().Single().IsTriggered(pair).Should().BeFalse();
    }

    [Fact]
    public async Task TheOrderPromptAndStackDistinguishTheWallsTwoFirings()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Memnite"]),
            new Seat(Battlefield: ["Wall of Frost", "High Ground"]), new Seat());
        using var facade = table.Facade;
        var wall = table.In(table.Bob, ZoneType.Battlefield, "Wall of Frost");
        foreach (var name in new[] { "Grizzly Bears", "Memnite" })
        {
            var attacker = table.In(table.Alice, ZoneType.Battlefield, name);
            table.Attack.Add(attacker.InstanceId);
            table.Blocks.Add((wall.InstanceId, attacker.InstanceId));
        }
        string[] order = [], stacked = [];
        table.Observe = p =>
        {
            if (p.TriggerOptions is { Count: 2 } choices) order = choices.Select(o => o.Text).ToArray();
            if (facade.CurrentPhase == Blocks && table.StackCount == 2)
                stacked = facade.GetState().Stack.Select(o => o.Description).ToArray();
        };

        await table.RunAsync(_ => null, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        order.Should().ContainSingle(text => text.Contains("Grizzly Bears"));
        order.Should().ContainSingle(text => text.Contains("Memnite"));
        stacked.Should().BeEquivalentTo(order);
    }

    [Fact]
    public async Task WallOfFrostFiresForEachCreatureItBlocksAndHoldsBoth()
    {
        using var game = NewGame();
        var wall = Real(game, game.Alice, "Wall of Frost");
        game.Place(game.Alice, "High Ground");
        var first = Body(game, game.Bob, "First attacker", 1, 3);
        var second = Body(game, game.Bob, "Second attacker", 2, 3);
        Attack(game, game.Bob, (first, game.Alice), (second, game.Alice));
        Block(game, game.Alice, (wall, first), (wall, second));
        var resolved = ResolvedFrom(game, wall);
        var named = Array.Empty<ICard?>();
        AtPriority(game, game.Bob, Blocks, () => named = Stacked(game, wall).Select(t => t.TriggeringObject?.Card).ToArray());

        await game.RunTurnAsync(game.Bob);

        named.Should().BeEquivalentTo(new ICard[] { first, second });
        resolved.Should().HaveCount(2);
        await game.RunTurnAsync(game.Bob, turn: 5);
        (first.IsTapped, second.IsTapped).Should().Be((true, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CounteringOneWallOfFrostFiringLeavesTheOtherAttackerHeld(bool counterSecond)
    {
        using var game = NewGame();
        var wall = Real(game, game.Alice, "Wall of Frost");
        game.Place(game.Alice, "High Ground");
        var first = Body(game, game.Bob, "First attacker", 1, 3);
        var second = Body(game, game.Bob, "Second attacker", 2, 3);
        Attack(game, game.Bob, (first, game.Alice), (second, game.Alice));
        Block(game, game.Alice, (wall, first), (wall, second));
        var countered = counterSecond ? second : first;
        var held = counterSecond ? first : second;
        var counterspell = CounterAt(game, Blocks, wall, countered);

        await game.RunTurnAsync(game.Bob);
        counterspell.Zone.Should().Be(ZoneType.Graveyard);
        await game.RunTurnAsync(game.Bob, turn: 5);

        (held.IsTapped, countered.IsTapped).Should().Be((true, false));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task BrimazMakesACatBlockingEachCreatureItBlocks(bool stolen, bool doubled)
    {
        using var game = NewGame();
        var brimaz = Real(game, game.Alice, "Brimaz, King of Oreskos");
        var controller = stolen ? game.Carol : game.Alice;
        if (stolen) { brimaz.SetController(controller); brimaz.ClearSummoningSickness(); }
        game.Place(controller, "High Ground");
        if (doubled) game.Place(controller, "Parallel Lives");
        var first = Body(game, game.Bob, "First attacker", 0, 9);
        var second = Body(game, game.Bob, "Second attacker", 0, 9);
        Attack(game, game.Bob, (first, controller), (second, controller));
        Block(game, controller, (brimaz, first), (brimaz, second));
        var blocked = new List<ICard>();
        AtPriority(game, game.Bob, Damage, () =>
        {
            foreach (var cat in controller.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.Name == "Cat Soldier Token"))
                blocked.AddRange(game.Game.Combat!.AttackersBlockedBy(cat));
        });
        var resolved = ResolvedFrom(game, brimaz);

        await game.RunTurnAsync(game.Bob);

        resolved.Should().HaveCount(2);
        blocked.Should().BeEquivalentTo(doubled
            ? new ICard[] { first, first, second, second }
            : new ICard[] { first, second });
    }

    [Theory]
    [InlineData("blink attacker")]
    [InlineData("remove attacker")]
    [InlineData("kill Brimaz")]
    public async Task BrimazNamesTheAttackerItBlocked(string response)
    {
        using var game = NewGame();
        var brimaz = Real(game, game.Alice, "Brimaz, King of Oreskos");
        var attacker = Body(game, game.Bob, "Attacker", 0, 9);
        Attack(game, game.Bob, (attacker, game.Alice));
        Block(game, game.Alice, (brimaz, attacker));
        var cats = -1;
        var blocking = -1;
        AtPriority(game, game.Bob, Blocks, () =>
        {
            switch (response)
            {
                case "blink attacker": Blink(game, attacker); break;
                case "remove attacker": attacker.RemoveFromCombat(); break;
                default: game.Leave(brimaz, ZoneType.Graveyard); break;
            }
        });
        AtPriority(game, game.Bob, Damage, () =>
        {
            var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.Name == "Cat Soldier Token").ToArray();
            cats = tokens.Length;
            blocking = tokens.Count(t => game.Game.Combat!.IsBlocking(t));
        });

        await game.RunTurnAsync(game.Bob);

        cats.Should().Be(1, "CR 509.4a: the token is created whether or not it can block");
        blocking.Should().Be(response == "kill Brimaz" ? 1 : 0, "CR 400.7, 509.4a");
    }

    // ── CR 508.3a, 509.3a: "attacks or blocks" once per declaration ──────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArchitectMakesOneSpiritForTheAttackOrForTheDeclarationItBlocksIn(bool attacks)
    {
        using var game = NewGame();
        var architect = Real(game, game.Alice, "Architect of Restoration");
        var first = Body(game, game.Bob, "First", 1, 9);
        var second = Body(game, game.Bob, "Second", 1, 9);
        if (attacks)
        {
            Attack(game, game.Alice, (architect, game.Bob));
            Block(game, game.Bob, (first, architect), (second, architect));
        }
        else
        {
            game.Place(game.Alice, "High Ground");
            Attack(game, game.Bob, (first, game.Alice), (second, game.Alice));
            Block(game, game.Alice, (architect, first), (architect, second));
        }
        var resolved = ResolvedFrom(game, architect);

        await game.RunTurnAsync(attacks ? game.Alice : game.Bob);

        resolved.Should().ContainSingle();
        Tokens(game, game.Alice, "Spirit Token").Should().Be(1);
        architect.Abilities.OfType<TriggeredAbility>().Should().ContainSingle("the card prints one ability");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SmugglersCopterLootsOnceForTheAttackOrTheDeclaration(bool attacks)
    {
        using var game = NewGame();
        var copter = Real(game, game.Alice, "Smuggler's Copter");
        Body(game, game.Alice, "Pilot", 2, 2);
        var first = Body(game, game.Bob, "First", 1, 1);
        var second = Body(game, game.Bob, "Second", 1, 1);
        game.Place(game.Alice, "Plains", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        if (attacks) Attack(game, game.Alice, (copter, game.Bob));
        else
        {
            game.Place(game.Alice, "High Ground");
            Attack(game, game.Bob, (first, game.Alice), (second, game.Alice));
            Block(game, game.Alice, (copter, first), (copter, second));
        }
        var active = attacks ? game.Alice : game.Bob;
        var crew = copter.Abilities.OfType<IActivatedAbility>().Single();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat,
            _ => new PriorityAction.ActivateAbility(crew, []));
        var resolved = ResolvedFrom(game, copter);

        await game.RunTurnAsync(active);

        resolved.Should().ContainSingle();
    }

    // ── CR 509.3c: "becomes blocked" ─────────────────────────────────────

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task IchorclawMyrBecomesBlockedOnce(bool putBlocking, int blockers)
    {
        using var game = NewGame();
        var myr = (Creature)Real(game, game.Alice, "Ichorclaw Myr");
        var declared = Enumerable.Range(0, blockers).Select(i => Body(game, game.Bob, $"Blocker {i}", 0, 9)).ToArray();
        var put = Enumerable.Range(0, blockers).Select(i => new Creature($"Put {i}", "{1}", 0, 9)).ToArray();
        Attack(game, game.Alice, (myr, game.Bob));
        Block(game, game.Bob, putBlocking ? [] : declared.Select(b => ((Permanent)b, (Permanent)myr)).ToArray());
        if (putBlocking)
            AtPriority(game, game.Alice, Blocks, () =>
            {
                foreach (var creature in put)
                {
                    game.Enter(game.Bob, creature);
                    EntersAttacking.Block(creature, myr);
                }
            });
        var resolved = ResolvedFrom(game, myr);
        var power = 0;
        AtPriority(game, game.Alice, Damage, () => power = myr.Power);

        await game.RunTurnAsync(game.Alice);

        resolved.Should().ContainSingle("CR 509.3c");
        power.Should().Be(3);
    }

    [Fact] // CR 509.3c, d — an effect with no blocker has only the became-blocked occurrence.
    public async Task BecomingBlockedWithoutACreatureDoesNotMakeAPair()
    {
        using var game = NewGame();
        var myr = Real(game, game.Alice, "Ichorclaw Myr");
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var wall = Real(game, game.Bob, "Wall of Frost");
        Attack(game, game.Alice, (myr, game.Bob), (gorgon, game.Bob));
        Block(game, game.Bob);
        var counts = new[] { myr, gorgon, wall }.Select(c => ResolvedFrom(game, c)).ToArray();
        AtPriority(game, game.Alice, Blocks, () =>
        {
            game.Services.Triggers.EvaluateTriggers(new AttackerBecameBlockedEvent(myr.Ref));
            game.Services.Triggers.EvaluateTriggers(new AttackerBecameBlockedEvent(gorgon.Ref));
        });

        await game.RunTurnAsync(game.Alice);

        counts.Select(c => c.Count).Should().Equal(1, 0, 0);
    }

    [Fact]
    public async Task ABlinkedIchorclawMyrIsANewObjectAndIsNotPumped()
    {
        using var game = NewGame();
        var myr = (Creature)Real(game, game.Alice, "Ichorclaw Myr");
        var blocker = Body(game, game.Bob, "Blocker", 0, 9);
        Attack(game, game.Alice, (myr, game.Bob));
        Block(game, game.Bob, (blocker, myr));
        var power = 0;
        AtPriority(game, game.Alice, Blocks, () => Blink(game, myr));
        AtPriority(game, game.Alice, Damage, () => power = myr.Power);

        await game.RunTurnAsync(game.Alice);

        power.Should().Be(1, "CR 400.7");
    }

    // ── CR 509.3b, 509.3d: "blocks or becomes blocked by a nonblack creature" ──

    [Theory] // CR 509.3f, 613.1e — use the other creature's colour at the block.
    [InlineData(true)]
    [InlineData(false)]
    public async Task GorgonRecluseChecksTheEffectiveColourOfACreaturePutBlocking(bool black)
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var blocker = new Creature("Blocker", black ? "{1}" : "{B}", 0, 9);
        Attack(game, game.Alice, (gorgon, game.Bob));
        Block(game, game.Bob);
        AtPriority(game, game.Alice, Blocks, () =>
        {
            game.Enter(game.Bob, blocker);
            game.Services.Effects.Register(ColorEffects.BecomesColors(blocker,
                [black ? ManaColor.Black : ManaColor.White]));
            EntersAttacking.Block(blocker, gorgon);
        });

        await game.RunTurnAsync(game.Alice);

        blocker.Zone.Should().Be(black ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task GorgonRecluseDestroysEachCreatureAtEndOfCombat(int seats, bool gorgonLeaves)
    {
        using var game = NewGame(seats);
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var defender = game.Players[seats - 1];
        var second = Body(game, defender, "Second", 0, 9);
        var black = game.Place(defender, new Creature("Black", "{B}", 0, 9));
        Attack(game, game.Alice, (gorgon, defender));
        Block(game, defender, (second, gorgon), (black, gorgon));
        var named = new List<ICard?>();
        var delayed = 0;
        AtPriority(game, game.Alice, Blocks, () =>
        {
            named.AddRange(Stacked(game, gorgon).Select(t => t.TriggeringObject?.Card));
            if (gorgonLeaves) game.Leave(gorgon, ZoneType.Graveyard);
        });
        AtPriority(game, game.Alice, EndOfCombat, () => delayed = Stacked(game, gorgon).Length);

        await game.RunTurnAsync(game.Alice);

        named.Should().BeEquivalentTo(new ICard[] { second }, "black creatures are not named (CR 509.3f)");
        delayed.Should().Be(1, "CR 603.7, 511.2");
        second.Zone.Should().Be(ZoneType.Graveyard);
        black.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GorgonRecluseBlockingTwoCreaturesFiresTwiceAndEachCanBeCountered(bool counterOne)
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        game.Place(game.Alice, "High Ground");
        var first = Body(game, game.Bob, "First", 0, 9);
        var second = Body(game, game.Bob, "Second", 0, 9);
        Attack(game, game.Bob, (first, game.Alice), (second, game.Alice));
        Block(game, game.Alice, (gorgon, first), (gorgon, second));
        if (counterOne) CounterAt(game, Blocks, gorgon, first);

        await game.RunTurnAsync(game.Bob);

        first.Zone.Should().Be(counterOne ? ZoneType.Battlefield : ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACounteredDestroyDoesNotTriggerAgainInALaterCombat()
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var blocker = Body(game, game.Bob, "Blocker", 0, 9);
        Attack(game, game.Alice, (gorgon, game.Bob));
        Block(game, game.Bob, (blocker, gorgon));
        var counterspell = CounterAt(game, EndOfCombat, gorgon);
        ExtraCombat(game);
        var steps = game.Record<StepStartedEvent>();

        await game.RunTurnAsync(game.Alice);

        steps.Count(e => e.StepType == EndOfCombat).Should().Be(2);
        counterspell.Zone.Should().Be(ZoneType.Graveyard);
        blocker.Zone.Should().Be(ZoneType.Battlefield, "CR 603.7b: a delayed ability triggers once");
        game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
    }

    [Fact]
    public async Task EachCombatPhaseDestroysAtItsOwnEnd()
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var first = Body(game, game.Bob, "First", 0, 9);
        var second = Body(game, game.Bob, "Second", 0, 9);
        Attack(game, game.Bob, (first, game.Alice));
        Block(game, game.Alice, (gorgon, first));
        Attack(game, game.Bob, (second, game.Alice));
        Block(game, game.Alice, (gorgon, second));
        ExtraCombat(game);
        var atSecondBlocks = (ZoneType.Battlefield, ZoneType.Battlefield);
        game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(_ => atSecondBlocks = (first.Zone, second.Zone));

        await game.RunTurnAsync(game.Bob);

        atSecondBlocks.Should().Be((ZoneType.Graveyard, ZoneType.Battlefield));
        (first.Zone, second.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard));
    }

    [Theory]
    [InlineData("steal")]
    [InlineData("blink")]
    [InlineData("face change")]
    [InlineData("combat emptied")]
    public async Task GorgonRecluseDestroysTheObjectItNamedWhoeverControlsIt(string change)
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var blocker = Body(game, game.Bob, "Blocker", 0, 9);
        Attack(game, game.Alice, (gorgon, game.Bob));
        Block(game, game.Bob, (blocker, gorgon));
        AtPriority(game, game.Alice, Damage, () =>
        {
            switch (change)
            {
                case "steal": blocker.SetController(game.Carol); break;
                case "blink": Blink(game, blocker); break;
                case "combat emptied": gorgon.RemoveFromCombat(); break; // the only attacker (CR 508.8, 511.2)
                default: blocker.SetTokenColors([ManaColor.Black]); break;
            }
        });

        await game.RunTurnAsync(game.Alice);

        blocker.Zone.Should().Be(change == "blink" ? ZoneType.Battlefield : ZoneType.Graveyard,
            "CR 400.7 ends the object; its controller and colour do not (509.3f)");
    }

    // ── CR 509.3a, 509.3b: a creature put onto the battlefield blocking ──

    [Theory]
    [InlineData("Wall of Frost")]
    [InlineData("Architect of Restoration")]
    [InlineData("Gorgon Recluse")]
    [InlineData("Brimaz, King of Oreskos")]
    public async Task ACreaturePutBlockingDoesNotItselfBlock(string name)
    {
        using var game = NewGame();
        var attacker = Body(game, game.Bob, "Attacker", 0, 9);
        var put = Build(game, game.Alice, name);
        Attack(game, game.Bob, (attacker, game.Alice));
        Block(game, game.Alice);
        var stacked = -1;
        AtPriority(game, game.Bob, Blocks, () =>
        {
            game.Enter(game.Alice, put);
            EntersAttacking.Block(put, attacker);
        });
        AtPriority(game, game.Bob, Damage, () => stacked = game.Game.Combat!.IsBlocking(put) ? 1 : 0);
        var resolved = ResolvedFrom(game, put);

        await game.RunTurnAsync(game.Bob);

        stacked.Should().Be(1);
        resolved.Should().BeEmpty();
    }

    [Theory] // CR 509.3d, 509.4: a creature put blocking it becomes a blocker of it.
    [InlineData("Gorgon Recluse")]
    [InlineData("Ichorclaw Myr")]
    public async Task ACreaturePutBlockingItFiresItOnce(string name)
    {
        using var game = NewGame();
        var attacker = Real(game, game.Alice, name);
        var put = new Creature("Put", "{1}", 0, 9);
        Attack(game, game.Alice, (attacker, game.Bob));
        Block(game, game.Bob);
        AtPriority(game, game.Alice, Blocks, () =>
        {
            game.Enter(game.Bob, put);
            EntersAttacking.Block(put, attacker);
            EntersAttacking.Block(put, attacker);
        });
        var resolved = ResolvedFrom(game, attacker);

        await game.RunTurnAsync(game.Alice);

        resolved.Should().HaveCount(name == "Ichorclaw Myr" ? 1 : 2,
            "Gorgon Recluse's firing is followed by its delayed destroy");
    }

    [Fact] // CR 509.3c: it was blocked already.
    public async Task ASecondBlockerPutOnABlockedMyrAddsNothing()
    {
        using var game = NewGame();
        var myr = (Creature)Real(game, game.Alice, "Ichorclaw Myr");
        var declared = Body(game, game.Bob, "Declared", 0, 9);
        var put = new Creature("Put", "{1}", 0, 9);
        Attack(game, game.Alice, (myr, game.Bob));
        Block(game, game.Bob, (declared, myr));
        var power = 0;
        AtPriority(game, game.Alice, Blocks, () =>
        {
            game.Enter(game.Bob, put);
            EntersAttacking.Block(put, myr);
        });
        AtPriority(game, game.Alice, Damage, () => power = myr.Power);
        var resolved = ResolvedFrom(game, myr);

        await game.RunTurnAsync(game.Alice);

        resolved.Should().ContainSingle();
        power.Should().Be(3);
    }

    [Fact] // CR 800.4a: a delayed ability leaves with its controller.
    public async Task TheDestroyLeavesWithItsController()
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var attacker = Body(game, game.Bob, "Attacker", 0, 9);
        Attack(game, game.Bob, (attacker, game.Alice));
        Block(game, game.Alice, (gorgon, attacker));
        AtPriority(game, game.Bob, Damage, () => game.Game.ConcedeWhenNextChecked(game.Alice));

        await game.RunTurnAsync(game.Bob);

        game.Alice.HasLost.Should().BeTrue();
        attacker.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Copies and forks (#6048, #5533) ──────────────────────────────────

    [Fact] // CR 707.2, 603.3a — the copy fires for its own block and its controller at that time.
    public async Task TwoDefendersKeepTheirFiringsWhenACopyChangesHands()
    {
        using var game = NewGame(4);
        var original = Real(game, game.Bob, "Brimaz, King of Oreskos");
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        var first = Body(game, game.Alice, "First", 0, 9);
        var second = Body(game, game.Alice, "Second", 0, 9);
        Attack(game, game.Alice, (first, game.Bob), (second, game.Carol));
        Block(game, game.Bob, (original, first));
        Block(game, game.Carol, (copy, second));
        AtPriority(game, game.Alice, Blocks, () => copy.SetController(game.Players[3]));
        var blocked = new List<ICard>();
        AtPriority(game, game.Alice, Damage, () =>
        {
            foreach (var defender in new[] { game.Bob, game.Carol })
            {
                var cat = defender.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.Name == "Cat Soldier Token");
                blocked.AddRange(game.Game.Combat!.AttackersBlockedBy(cat));
            }
        });

        await game.RunTurnAsync(game.Alice);

        blocked.Should().Equal(first, second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyReportsTheStackedBlockFiringsItCannotRebuild(bool supplied)
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var blocker = Body(game, game.Bob, "Blocker", 0, 9);
        Attack(game, game.Alice, (gorgon, game.Bob));
        Block(game, game.Bob, (blocker, gorgon));
        var observed = false;
        AtPriority(game, game.Alice, Blocks, () =>
        {
            observed = true;
            var copy = SandboxGame.From(game.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true }, supplied ? game.Services.Stack : null);

            copy.State.IsComplete.Should().BeFalse("#5533 owns card triggers in a copy");
            if (supplied)
                copy.State.StackCopyIssues.Should().ContainSingle().Which.Reasons
                    .Should().Be(StackCopyReason.UnsupportedTrigger);
        });

        await game.RunTurnAsync(game.Alice);

        observed.Should().BeTrue();
        blocker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACopyReportsAWaitingBlockFiringItCannotRebuild()
    {
        using var game = NewGame();
        var wall = Body(game, game.Alice, "Blocker with a runtime trigger", 0, 7);
        var trigger = new TriggeredAbility(wall, game.Alice, Triggers.BlocksACreatureSelf(),
            effects: [new Effect("fixture action", () => Majik.Core.Primitives.Fx.GainLife(game.Alice, 1))],
            activeZones: [ZoneType.Battlefield]);
        wall.AddAbility(trigger);
        game.Services.Triggers.RegisterTriggeredAbility(trigger);
        var attacker = Body(game, game.Bob, "Attacker", 1, 3);
        Attack(game, game.Bob, (attacker, game.Alice));
        Block(game, game.Alice, (wall, attacker));
        SandboxGame? copy = null;
        var waiting = 0;
        game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(_ =>
        {
            waiting = game.Services.Triggers.WaitingOrDelayed.Count(t => ReferenceEquals(t.Source, wall));
            copy = SandboxGame.From(game.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack);
        });

        await game.RunTurnAsync(game.Bob);

        waiting.Should().Be(1);
        copy!.State.IsComplete.Should().BeFalse("#5533 owns card triggers in a copy");
        copy.State.OccurrenceIssues.Should().ContainSingle().Which.Reasons
            .Should().Be(StackCopyReason.UnsupportedTrigger);
        attacker.IsTapped.Should().BeTrue("the live game is untouched");
    }

    /// <summary>An unsupported delayed destroy is reported before the copy can run
    /// with the checked driver (#5533 step 5b).</summary>
    [Fact]
    public async Task ACopyMadeWhileTheDestroyWaitsForEndOfCombatReportsTheOmission()
    {
        using var game = NewGame();
        var gorgon = Real(game, game.Alice, "Gorgon Recluse");
        var blocker = Body(game, game.Bob, "Blocker", 0, 9);
        Attack(game, game.Alice, (gorgon, game.Bob));
        Block(game, game.Bob, (blocker, gorgon));
        var observed = false;
        AtPriority(game, game.Alice, Damage, () =>
        {
            observed = true;
            var waiting = Assert.Single(game.Services.Triggers.WaitingOrDelayed, t => ReferenceEquals(t.Source, gorgon));
            var copy = SandboxGame.From(game.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack);

            copy.State.OccurrenceIssues.Should().Equal(
                new TriggerOccurrenceIssue(TriggerOccurrenceLocation.DelayedRegistration, 0, waiting.Id,
                    null, StackCopyReason.UnsupportedTrigger));
            Assert.Throws<IncompleteStackCopyException>(() => _ = copy.Driver);
            copy.Game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
            var local = (Permanent)copy.State.CopyOf(blocker);
            Task.Run(async () =>
            {
                using (copy.UncheckedDriver.Open())
                {
                    copy.UncheckedDriver.BeginStep(EndOfCombat);
                    await copy.UncheckedDriver.PriorityRoundAsync();
                }
            }).GetAwaiter().GetResult();
            local.Zone.Should().Be(ZoneType.Battlefield);
            blocker.Zone.Should().Be(ZoneType.Battlefield, "the live game is untouched");
        });

        await game.RunTurnAsync(game.Alice);

        observed.Should().BeTrue();
        blocker.Zone.Should().Be(ZoneType.Graveyard);
    }
}
