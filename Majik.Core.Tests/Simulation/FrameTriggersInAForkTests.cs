using System.Reflection;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6048, PR 3 — a definition's triggered ability (<see cref="TriggeredAbilityDef"/>) is built again in a copy of the
/// game from its frame, for the copy's own bearer and seats (<see cref="TriggerProgram.FrameProgram"/>): a firing is
/// carried while it waits for the stack (CR 603.3) and while it is on it, with the identity, the controller and the
/// targets it had (CR 113.7a, 603.3a, 603.3d, 400.7), and the copy shares nothing with the game it was copied from
/// (CR 603.2-603.4, 603.10). Each shape is played live and in a copy, a sibling and a copy of a copy, with the stack
/// supplied or not (as the bot's search does), waiting and stacked, on three seats.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class FrameTriggersInAForkTests
{
    private const string Fixture = "Frame Bearer";

    private static TestSeat Seat() => new(Deck: ["Forest", "Island", "Swamp"]);

    private static TestGame Game() => new(alice: Seat(), bob: Seat(), carol: Seat());

    private static Permanent Bearer(Player owner, TriggerDef when, EffectDef effect, Seq<TargetSpec> targets = default,
        ZoneType functionsIn = ZoneType.Battlefield)
    {
        var definition = when is TriggerDef.AttachedCreatureHitsAPlayer { Attachment: Attachment.Equipped }
            ? CardDefinition.Artifact(Fixture, "").WithSubtype(CardSubtype.Equipment)
            : CardDefinition.Creature(Fixture, "", 2, 2);
        if (when is TriggerDef.SpellCastOfChosenCreatureType)
            definition.WithAbility(new AsEntersChoiceDef());
        return (Permanent)DefinitionBuild.Build(
            definition.WithAbility(new TriggeredAbilityDef(when, effect, targets) { FunctionsIn = functionsIn }), owner);
    }

    private static EffectDef Pump(int power, int toughness) => new EffectDef.ModifyPt(new Affected.ThisObject(),
        new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness), DurationDef.UntilEndOfTurn);

    /// <summary>One shape of frame: how it is set up and made to trigger, leaving exactly one firing waiting.</summary>
    private sealed record Shape(TriggerDef When, EffectDef Effect, Func<TestGame, Permanent, Task> Fire,
        bool Placed = true, ZoneType FunctionsIn = ZoneType.Battlefield);

    /// <summary>A shape in a file of its own, <c>FrameTriggersInAForkTests.[record].cs</c>. A new trigger record adds its
    /// case there, so two new records don't meet in this file.</summary>
    private abstract class ForkCase
    {
        internal abstract Shape Shape { get; }
    }

    private static Dictionary<string, Shape> WithTheCasesInTheirOwnFiles(Dictionary<string, Shape> shapes)
    {
        foreach (var type in typeof(FrameTriggersInAForkTests).GetNestedTypes(BindingFlags.NonPublic)
                     .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(ForkCase))))
        {
            var shape = ((ForkCase)Activator.CreateInstance(type, nonPublic: true)!).Shape;
            shapes.Add(shape.When.GetType().Name, shape);
        }

        return shapes;
    }

    private static readonly Dictionary<string, Shape> Shapes = WithTheCasesInTheirOwnFiles(new(StringComparer.Ordinal)
    {
        // CR 603.6a
        ["EntersSelf"] = new(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(3)),
            (game, bearer) => { game.Enter(game.Alice, bearer); return Task.CompletedTask; }, Placed: false),
        // CR 603.2: the step is part of the event
        ["EntersSelfDuringStep"] = new(new TriggerDef.EntersSelfDuringStep(StepStateType.DeclareAttackers),
            new EffectDef.GainLife(new QuantityDef.Fixed(3)), (game, bearer) =>
            {
                game.Game.CurrentStep = StepStateType.DeclareAttackers;
                game.Enter(game.Alice, bearer);
                return Task.CompletedTask;
            }, Placed: false),
        // CR 603.6c, 603.10a, 700.4
        ["DiesSelf"] = new(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)),
            (game, bearer) => { Kill(game, bearer); return Task.CompletedTask; }),
        // CR 603.6c, 603.10a, 700.4: another permanent's death, asked as it was on the battlefield.
        ["ObjectLeaves"] = new(new TriggerDef.ObjectLeaves(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature),
                DepartureEvent.Dies, Another: true), new EffectDef.Draw(new QuantityDef.Fixed(1)),
            (game, _) => { Kill(game, (Permanent)game.Place(game.Alice, "Grizzly Bears")); return Task.CompletedTask; }),
        // CR 603.6c, 603.10a: it looks back at its source however it left.
        ["LeavesSelf"] = new(new TriggerDef.LeavesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)),
            (game, bearer) => { Kill(game, bearer); return Task.CompletedTask; }),
        // CR 701.37b: the same permanent generates a firing only when it gains the designation.
        ["BecomesMonstrousSelf"] = new(new TriggerDef.BecomesMonstrousSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(3)),
            (game, bearer) =>
            {
                using var scope = game.Game.EnterScope();
                bearer.BecomeMonstrous();
                return Task.CompletedTask;
            }),
        // CR 603.6a, 603.6c, 603.10a, 700.4: the entering half; the dying half is in OtherHalves.
        ["EntersOrDiesSelf"] = new(new TriggerDef.EntersOrDiesSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(3)),
            (game, bearer) => { game.Enter(game.Alice, bearer); return Task.CompletedTask; }, Placed: false),
        // CR 603.2, 508.3a: the attacking half; the entering half is in OtherHalves.
        ["EntersOrAttacksSelf"] = new(new TriggerDef.EntersOrAttacksSelf(), Pump(2, 0),
            (game, bearer) => Evaluate(game, new CreatureAttacksEvent(bearer, game.Bob))),
        // CR 508.3a
        ["AttacksSelf"] = new(new TriggerDef.AttacksSelf(), Pump(2, 0),
            (game, bearer) => Evaluate(game, new CreatureAttacksEvent(bearer, game.Bob))),
        // CR 508.3a, 508.4: put a real declaration in combat so the first-attack flag is captured.
        [nameof(TriggerDef.FirstAttacksSelf)] = new(new TriggerDef.FirstAttacksSelf(), Pump(2, 0),
            (game, bearer) =>
            {
                LiveAttack.Declare(game.Alice, game.Bob, bearer);
                return Evaluate(game, new CreatureAttacksEvent(bearer, game.Bob));
            }),
        // CR 508.3a, 400.7: the firing keeps the exact attacker, distinct from the source.
        ["ObjectAttacks"] = new(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardSubtype.Dragon)),
            new EffectDef.ModifyPt(new Affected.TriggeringPermanent(), QuantityDef.Of(2), QuantityDef.Of(0), DurationDef.UntilEndOfTurn),
            (game, _) => Evaluate(game, new CreatureAttacksEvent((Permanent)game.Place(game.Alice, "Universal Automaton"), game.Bob))),
        // CR 508.3, 603.2: one firing for the declaration, carried after it was read.
        [nameof(TriggerDef.PlayerAttacks)] = new(new TriggerDef.PlayerAttacks(ObjectFilter.Is(CardType.Creature), 2),
            new EffectDef.Draw(new QuantityDef.Fixed(1)), (game, bearer) => Evaluate(game, new AttackersDeclaredEvent(
                LiveAttack.Declare(game.Alice, game.Bob, bearer, (Permanent)game.Place(game.Alice, "Grizzly Bears"))))),
        // CR 508.3a, 509.3a: a single trigger can observe either declaration.
        ["AttacksOrBlocksSelf"] = new(new TriggerDef.AttacksOrBlocksSelf(), Pump(2, 0),
            (game, bearer) => Evaluate(game, new CreatureAttacksEvent(bearer, game.Bob))),
        // CR 603.6a, 603.2c
        ["ObjectEnters"] = new(TriggerDef.ObjectEnters.Landfall, Pump(1, 1),
            (game, _) => { game.Enter(game.Alice, "Forest"); return Task.CompletedTask; }),
        // CR 510.2: the opponent damaged and the amount are this firing's "that player" and "that much".
        ["CombatDamageSelf"] = new(new TriggerDef.CombatDamageSelf(TriggerPlayer.AnOpponent), new EffectDef.DealDamage(
                DamagedPlayers.OpponentsExceptTriggeringPlayer, new QuantityDef.TriggeringCombatDamage()),
            (game, bearer) => Evaluate(game, new CombatDamageDealtEvent(bearer, game.Bob, 3))),
        // CR 301.5f, 510.2, 603.3: a hit by the equipped creature leaves a firing with that damage.
        [nameof(TriggerDef.AttachedCreatureHitsAPlayer)] = new(new TriggerDef.AttachedCreatureHitsAPlayer(Attachment.Equipped),
            new EffectDef.CreateCreatureTokens(new QuantityDef.TriggeringCombatDamage(), 1, 1, ManaColor.Green,
                Seq.Of(CardSubtype.Saproling), default),
            (game, bearer) =>
            {
                var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                bearer.AttachTo(host);
                using var scope = game.Game.EnterScope();
                DamageFunnel.Deal(game.Bob, 3, host, combat: true);
                return Task.CompletedTask;
            }),
        // CR 120.4, 603.2: damage from two sources is one occurrence, even after the recipient leaves.
        ["DamageReceivedSelf"] = new(new TriggerDef.DamageReceivedSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)),
            (game, bearer) =>
            {
                var first = game.Place(game.Bob, "Grizzly Bears");
                var second = game.Place(game.Carol, "Runeclaw Bear");
                using (DamageFunnel.Simultaneously())
                {
                    DamageFunnel.Deal(bearer, 1, first);
                    DamageFunnel.Deal(bearer, 1, second);
                }
                var firing = game.Services.Triggers.WaitingOrDelayed.Cast<TriggeredAbility>().Should().ContainSingle().Which;
                firing.TriggeringAmount.Should().Be(2);
                firing.TriggeringSpellManaValue.Should().BeNull();
                Kill(game, bearer);
                return Task.CompletedTask;
            }),
        // CR 510.2, 603.2c
        ["YourCreaturesHitAPlayer"] = new(new TriggerDef.YourCreaturesHitAPlayer(ObjectFilter.Any), new EffectDef.Draw(new QuantityDef.Fixed(1)),
            (game, bearer) => Evaluate(game, new CreaturesHitPlayer(game.Alice, game.Bob, [bearer]))),
        // CR 510.2, 603.2c: the same player's group keeps the exact qualifying damage and recipient.
        ["YourCreatureSubtypeGroupHitsAPlayer"] = new(new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer(CardSubtype.Dragon),
            new EffectDef.Draw(QuantityDef.Of(1)), (game, _) =>
            {
                var dealer = game.Place(game.Alice, "Universal Automaton");
                var other = game.Place(game.Alice, "Grizzly Bears");
                using (DamageFunnel.Simultaneously())
                {
                    DamageFunnel.Deal(game.Bob, 1, dealer, combat: true, events: game.Services.EventBus);
                    DamageFunnel.Deal(game.Bob, 2, other, combat: true, events: game.Services.EventBus);
                }
                return Task.CompletedTask;
            }),
        // CR 510.2: keep the exact creature that dealt this hit while the ability waits or resolves.
        ["YourCreatureSubtypeHitsAPlayer"] = new(new TriggerDef.YourCreatureSubtypeHitsAPlayer(CardSubtype.Dinosaur),
            new EffectDef.Draw(QuantityDef.Of(1)), (game, _) =>
            {
                var dealer = (Permanent)game.Place(game.Alice, "Universal Automaton");
                return Evaluate(game, new CombatDamageDealtEvent(dealer, game.Bob, 1));
            }),
        // CR 510.2, 603.2c: each creature that hits is kept with its firing, with the player it hit.
        ["ObjectHitsAPlayer"] = new(new TriggerDef.ObjectHitsAPlayer(ObjectFilter.Any), new EffectDef.Draw(QuantityDef.Of(1)),
            (game, _) =>
            {
                var dealer = (Permanent)game.Place(game.Alice, "Universal Automaton");
                return Evaluate(game, new CombatDamageDealtEvent(dealer, game.Bob, 1));
            }),
        // CR 503.1a, 603.2
        ["YourStep"] = new(new TriggerDef.YourStep(StepStateType.Upkeep), new EffectDef.GainLife(new QuantityDef.Fixed(2)),
            (game, _) => Evaluate(game, new StepStartedEvent(StepStateType.Upkeep, game.Alice))),
        // CR 702.62a: the firing names the exact object whose time counters drained in exile.
        [nameof(TriggerDef.SuspendEvent)] = new(new TriggerDef.SuspendEvent(SuspendTrigger.LastCounter),
            new EffectDef.GainLife(QuantityDef.Of(2)), async (game, bearer) =>
            {
                bearer.AddExileTimeCounters(1);
                var context = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null);
                (await bearer.RemoveExileTimeCountersAsync(1, context)).Should().Be(1);
            }, FunctionsIn: ZoneType.Exile),
        // CR 603.8: the counters are there as state-based actions are checked; the firing exiles its own source.
        [nameof(TriggerDef.SelfCounterState)] = new(new TriggerDef.SelfCounterState(CounterType.Page, 4, "this creature"),
            new EffectDef.IfYouDo(new EffectDef.Exile(new Affected.ThisObject("it")), new EffectDef.GainLife(QuantityDef.Of(4))),
            (game, bearer) =>
            {
                using (game.Game.EnterScope()) CountersService.Add(bearer, CounterType.Page, 4);
                game.CheckStateBasedActions();
                return Task.CompletedTask;
            }),
        // CR 503.1a, 603.3a: a third seat's upkeep creates the bearer controller's Saproling.
        [nameof(TriggerDef.EachUpkeep)] = new(new TriggerDef.EachUpkeep(),
            new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 1, 1, ManaColor.Green, Seq.Of(CardSubtype.Saproling), default),
            (game, _) => Evaluate(game, new StepStartedEvent(StepStateType.Upkeep, game.Carol))),
        // CR 505.1, 603.3a: a main-phase firing carries its controller and mana source.
        ["YourMainPhase"] = new(new TriggerDef.YourMainPhase(), new EffectDef.AddFixedMana("{G}{G}"),
            (game, _) => Evaluate(game, new StepStartedEvent(StepStateType.PostCombatMain, game.Alice))),
        // CR 507.2, 603.2: the combat belongs to another seat, while the firing doubles its own team.
        ["EachCombat"] = new(new TriggerDef.EachCombat(),
            new EffectDef.DoublePowerAndToughness(new Affected.Each(Selector.Permanents(
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), distributive: true)),
            (game, _) => Evaluate(game, new StepStartedEvent(StepStateType.BeginningOfCombat, game.Carol))),
        // CR 601.2i, 113.7a: the firing keeps its controller if both the permanent and spell leave.
        ["SpellCast"] = new(new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)),
            new EffectDef.Draw(new QuantityDef.Fixed(1)), async (game, bearer) =>
            {
                var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
                game.AddMana(game.Alice, "1G");
                (await game.CastAsync(game.Alice, creature)).Should().BeTrue();
                Kill(game, bearer);
                using var scope = game.Game.EnterScope();
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
            }),
        // CR 601.2i, 603.2. The second cast counts even if neither spell resolves.
        [nameof(TriggerDef.NthSpellEachTurn)] = new(new TriggerDef.NthSpellEachTurn(2),
            new EffectDef.Draw(QuantityDef.Of(1)), async (game, _) =>
            {
                for (var i = 0; i < 2; i++)
                {
                    game.Services.Triggers.PendingCount.Should().Be(0, "only the second spell triggers the ability");
                    var fog = game.Place(game.Bob, "Fog", ZoneType.Hand);
                    game.AddMana(game.Bob, "G");
                    (await game.CastAsync(game.Bob, fog)).Should().BeTrue();
                    using var scope = game.Game.EnterScope();
                    Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
                }
            }),
        // CR 707.10, 603.3a: the firing of a copied spell is carried as that of a cast one.
        [nameof(TriggerDef.SpellCastOrCopied)] = new(new TriggerDef.SpellCastOrCopied(new CostSpellFilter.Type(CardType.Instant)),
            new EffectDef.Draw(new QuantityDef.Fixed(1)), async (game, bearer) =>
            {
                var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
                game.AddMana(game.Alice, "R");
                (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
                // The source arrives after the cast, so the one firing carried is the copy's.
                game.Place(game.Alice, bearer);
                using var scope = game.Game.EnterScope();
                SpellCopier.PushCopyOfTopSpell(game.Services.Stack, (Spell)game.Services.Stack.Top!);
                // CR 113.7a: the firing is carried with the copy and its original gone.
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
            }, Placed: false),
        // CR 607.2d, 608.2h, 707.10: the cast read by the linked choice can leave before the firing is carried.
        [nameof(TriggerDef.SpellCastOfChosenCreatureType)] = new(new TriggerDef.SpellCastOfChosenCreatureType(),
            new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep), async (game, bearer) =>
            {
                ChosenSubtypeSpellCopyTests.ChooseType(game.Script(game.Alice), "Bear");
                await game.EnterAsync(game.Alice, bearer);
                var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
                game.AddMana(game.Alice, "1G");
                (await game.CastAsync(game.Alice, creature)).Should().BeTrue();
                using var scope = game.Game.EnterScope();
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
            }, Placed: false),
        // CR 202.3, 601.2i: the hand cast supplies a fixed amount even after the source and spell leave.
        [nameof(TriggerDef.SpellCastFromHand)] = new(new TriggerDef.SpellCastFromHand(),
            new EffectDef.GainLife(QuantityDef.Of(3)), async (game, bearer) =>
            {
                var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
                game.AddMana(game.Alice, "1G");
                (await game.CastAsync(game.Alice, creature)).Should().BeTrue();
                game.Services.Triggers.WaitingOrDelayed.Cast<TriggeredAbility>().Should().ContainSingle()
                    .Which.TriggeringAmount.Should().Be(2);
                Kill(game, bearer);
                using var scope = game.Game.EnterScope();
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
            }),
        // CR 115.7, 113.7a: keep the player even after both stack operand and source leave.
        ["BecomesTarget"] = new(new TriggerDef.BecomesTarget(ObjectFilter.Is(CardSubtype.Dragon)),
            new EffectDef.DealDamage(new Affected.TriggeringPlayer(), new QuantityDef.Fixed(3)), async (game, bearer) =>
            {
                var dragon = game.Place(game.Alice, "Universal Automaton");
                var bolt = game.Place(game.Carol, "Lightning Bolt", ZoneType.Hand);
                game.SetTurn(game.Carol);
                game.AddMana(game.Carol, "R");
                (await game.CastAsync(game.Carol, bolt, dragon)).Should().BeTrue();
                Kill(game, bearer);
                using var scope = game.Game.EnterScope();
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
            }),
        // CR 700.14, 113.7a: the real payment triggers, then its source is sacrificed for the other cost.
        ["Expend"] = new(new TriggerDef.Expend(1), new EffectDef.GainLife(new QuantityDef.Fixed(2)),
            async (game, bearer) =>
            {
                var rites = game.Place(game.Alice, "Village Rites", ZoneType.Hand);
                game.Script(game.Alice).QueueFromBattlefield(bearer);
                game.AddMana(game.Alice, "B");
                (await game.CastAsync(game.Alice, rites)).Should().BeTrue();
                bearer.Zone.Should().Be(ZoneType.Graveyard);
                // The firing still exists after the spell is countered (CR 700.14).
                using var scope = game.Game.EnterScope();
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
            }),
    });

    /// <summary>The event of a two-event trigger that <see cref="Shapes"/> does not fire, each half carried alone, and the other
    /// forms of entry and attack triggers.</summary>
    private static readonly Dictionary<string, Shape> OtherHalves = new(StringComparer.Ordinal)
    {
        // CR 603.6c, 603.10a, 700.4
        ["EntersOrDiesSelf"] = new(new TriggerDef.EntersOrDiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)),
            (game, bearer) => { Kill(game, bearer); return Task.CompletedTask; }),
        // CR 603.6a, 603.2
        ["EntersOrAttacksSelf"] = new(new TriggerDef.EntersOrAttacksSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(3)),
            (game, bearer) => { game.Enter(game.Alice, bearer); return Task.CompletedTask; }, Placed: false),
        // CR 509.3a: the block declaration names the same bearer independently of the attacker.
        ["AttacksOrBlocksSelf"] = new(new TriggerDef.AttacksOrBlocksSelf(), Pump(2, 0),
            (game, bearer) =>
            {
                var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
                using var scope = game.Game.EnterScope();
                var combat = LiveAttack.Declare(game.Bob, game.Alice, attacker);
                LiveAttack.Block(bearer, attacker);
                return Evaluate(game, new BlockersDeclaredEvent(combat));
            }),
        // CR 508.3a: a changeling arriving after declaration cannot undo the firing.
        ["AttacksSelf: while"] = new(new TriggerDef.AttacksSelf
            { While = new ConditionDef.YouControlNone(ObjectFilter.Is(CardSubtype.Dinosaur) & ObjectFilter.Other) },
            Pump(2, 0), async (game, bearer) =>
            {
                await Evaluate(game, new CreatureAttacksEvent(bearer, game.Bob));
                game.Enter(game.Alice, "Universal Automaton");
            }),
        // CR 603.6a, 603.2: "another creature with power 2 or less", and the permanent that entered is this firing's "it".
        ["ObjectEnters: another, and it"] = new(new TriggerDef.ObjectEnters(TriggerPlayer.You,
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtMost(2), Another: true),
            EffectDef.Pump(new Affected.TriggeringPermanent(), new QuantityDef.Fixed(3), new QuantityDef.Fixed(0)),
            (game, _) => { game.Enter(game.Alice, "Grizzly Bears"); return Task.CompletedTask; }),
        // CR 113.7a, 603.3a: a token-producing firing keeps its controller after its source leaves.
        ["ObjectEnters: create a creature token"] = new(new TriggerDef.ObjectEnters(TriggerPlayer.You,
                ObjectFilter.Is(CardSubtype.Dragon) & !ObjectFilter.Token, Another: true),
            new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 5, 5, ManaColor.Red, Seq.Of(CardSubtype.Dragon), Seq.Of("Flying")),
            (game, bearer) =>
            {
                game.Enter(game.Alice, "Universal Automaton");
                game.Leave(bearer, ZoneType.Exile);
                return Task.CompletedTask;
            }),
        // The source's own entry, which its filter does not say.
        ["ObjectEnters: or self"] = new(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon),
                Another: true, OrSelf: true, PrintedReference: "this creature"), Pump(2, 0),
            (game, bearer) => { game.Enter(game.Alice, bearer); return Task.CompletedTask; }, Placed: false),
        // CR 603.2c: one firing for two that enter together, with no "it".
        ["ObjectEnters: one or more, an opponent's"] = new(new TriggerDef.ObjectEnters(TriggerPlayer.AnOpponent,
                ObjectFilter.Is(CardType.Creature), OneOrMore: true), Pump(2, 0),
            (game, _) =>
            {
                var cards = new[] { "Grizzly Bears", "Hill Giant" }.Select(n => game.Place(game.Bob, n, ZoneType.Hand)).ToArray();
                using var scope = game.Game.EnterScope();
                using var together = game.Services.Zones.Simultaneously();
                foreach (var card in cards) game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
                return Task.CompletedTask;
            }),
    };

    public static IEnumerable<object[]> OtherHalfCases() =>
        from name in OtherHalves.Keys
        from stacked in new[] { false, true }
        from supplied in new[] { false, true }
        select new object[] { name, stacked, supplied };

    public static IEnumerable<object[]> Cases() =>
        from name in Shapes.Keys
        from stacked in new[] { false, true }
        from supplied in new[] { false, true }
        select new object[] { name, stacked, supplied };

    private static Task Evaluate(TestGame game, GameEvent e)
    {
        game.Services.Triggers.EvaluateTriggers(e);
        return Task.CompletedTask;
    }

    private static void Kill(TestGame game, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }

    /// <summary>The copy's own agents, by seat, so a case can answer what the copy asks.</summary>
    private sealed class Agents
    {
        public Dictionary<Guid, ScriptedAgent> BySeat { get; } = [];

        public ScriptedAgent Make(Player seat) => BySeat[seat.Id] = new ScriptedAgent { PlainAnswers = true };
    }

    private static SandboxGame Copy(Majik.Core.Game.Game game, bool supplied, Agents? agents = null) =>
        SandboxGame.From(game.Players, new GameRandom(1), (agents ?? new Agents()).Make,
            supplied ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    /// <summary>What a seat has: life, cards in hand, mana, and the power of each creature it controls.</summary>
    private static string Outcome(Majik.Core.Game.Game game)
    {
        using var scope = game.EnterScope();
        return string.Join(" | ", game.Players.Select(player =>
            $"{player.LifeTotal}/{player.Zones.Hand.GetCards().Count()}/{player.ManaPool.Counts}/"
            + string.Join(",", player.Zones.Battlefield.GetCards().OfType<Permanent>().OrderBy(c => c.Name, StringComparer.Ordinal)
                .ThenBy(c => c.InstanceId).Select(c => $"{c.Name}:{c.GetEffectivePower()}"))));
    }

    private static async Task DriveAsync(SandboxGame copy)
    {
        using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
    }

    private static async Task DriveAsync(TestGame live) => await live.ResolveAsync();

    [Theory]
    [MemberData(nameof(Cases))]
    public Task EveryFrameShape_IsCarriedWhileItWaitsAndWhileItIsStacked_AndResolvesInTheCopyOnly(
        string name, bool stacked, bool supplied) => CarriedAsync(name, Shapes[name], stacked, supplied);

    [Theory] // Multiple event heads and qualified variants carry the firing they produced.
    [MemberData(nameof(OtherHalfCases))]
    public Task TheOtherHalfOfATwoEventTrigger_IsCarriedToo(string name, bool stacked, bool supplied) =>
        CarriedAsync(name, OtherHalves[name], stacked, supplied);

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "Garruk's Uprising")]
    [InlineData(true, "Garruk's Uprising")]
    [InlineData(false, "Beastbond Outcaster")]
    [InlineData(true, "Beastbond Outcaster")]
    public async Task AnInterveningIf_IsRecheckedAgainstTheChildForksOwnBoard(bool stacked, string? entering)
    {
        using var live = Game();
        var witness = (Permanent)live.Place(live.Alice, "Serra Angel");
        if (entering is null)
        {
            var frame = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep),
                new EffectDef.Draw(new QuantityDef.Fixed(1)))
            {
                If = new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4)),
            };
            var source = (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment(Fixture, "").WithAbility(frame).Build(), live.Alice);
            live.Place(live.Alice, source);
            await Evaluate(live, new StepStartedEvent(StepStateType.Upkeep, live.Alice));
        }
        else
        {
            live.Enter(live.Alice, entering);
        }
        live.Services.Triggers.PendingCount.Should().Be(1);
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var fork = Copy(live.Game, supplied: true);
        var child = Copy(fork.Game, supplied: true);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            var firing = (TriggeredAbility)(stacked ? copy.Game.Services.Stack.Top! : copy.Game.Services.Triggers.WaitingOrDelayed.Single());
            firing.Program.Should().BeOfType<TriggerProgram.FrameProgram>().Which.HasInterveningIf.Should().BeTrue();
            firing.ControllerWhenTriggered.Should().BeSameAs(copy.Game.Players[0]);
        }
        using (child.Game.EnterScope())
        {
            child.Game.Services.Zones.MoveCard(Of(child.Game, witness), ZoneType.Battlefield, ZoneType.Graveyard);
        }

        await DriveAsync(child);
        child.Game.Players[0].Zones.Hand.Count.Should().Be(0, "only the child lost the creature named by the condition (CR 603.4)");
        Fingerprint(live.Game).Should().Be(before);
        await DriveAsync(fork);
        await DriveAsync(live);
        fork.Game.Players[0].Zones.Hand.Count.Should().Be(1);
        live.Alice.Zones.Hand.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OptionalDrawPreservesTheQuestionAndLetsNestedForksAnswerIndependently(bool stacked)
    {
        using var live = Game();
        var frame = new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(3), Another: true),
            new EffectDef.Draw(new QuantityDef.Fixed(1))) { Optional = true };
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Creature(Fixture, "", 4, 4).WithAbility(frame).Build(), live.Alice);
        live.Place(live.Alice, source);
        live.Enter(live.Alice, "Hill Giant");
        live.Leave(source, ZoneType.Exile);
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var forkAgents = new Agents();
        var fork = Copy(live.Game, supplied: true, forkAgents);
        var childAgents = new Agents();
        var child = Copy(fork.Game, supplied: true, childAgents);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            var firing = (TriggeredAbility)(stacked ? copy.Game.Services.Stack.Top! : copy.Game.Services.Triggers.WaitingOrDelayed.Single());
            firing.Program.Should().BeAssignableTo<TriggerProgram.FrameProgram>().Which.Frame.Optional.Should().BeTrue();
            firing.OptionalPrompt!.Value.Question.Should().Be($"{Fixture}: draw a card?");
            firing.ControllerWhenTriggered.Should().BeSameAs(copy.Game.Players[0]);
        }

        var forkAgent = forkAgents.BySeat[fork.Game.Players[0].Id];
        var childAgent = childAgents.BySeat[child.Game.Players[0].Id];
        forkAgent.QueueYesNo(true);
        childAgent.QueueYesNo(false);
        await DriveAsync(child);
        await DriveAsync(fork);
        child.Game.Players[0].Zones.Hand.Count.Should().Be(0);
        fork.Game.Players[0].Zones.Hand.Count.Should().Be(1);
        childAgent.YesNoAsked.Should().Equal($"{Fixture}: draw a card?");
        forkAgent.YesNoAsked.Should().Equal($"{Fixture}: draw a card?");
        Fingerprint(live.Game).Should().Be(before);
        live.Script(live.Alice).YesNoAsked.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OptionalCastCountersCopiesAFiringAndForksTheChoice(bool stacked)
    {
        using var live = Game();
        var source = (Permanent)live.Place(live.Alice, "Taurean Mauler");
        live.SetTurn(live.Carol);
        var spell = live.Place(live.Carol, "Ornithopter", ZoneType.Hand);
        (await live.CastAsync(live.Carol, spell)).Should().BeTrue();
        using (live.Game.EnterScope()) Fx.Counter(live.Services.Stack, (Spell)live.Services.Stack.Top!);
        var waiting = (TriggeredAbility)live.Services.Triggers.WaitingOrDelayed.Single();
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var forkAgents = new Agents();
        var fork = Copy(live.Game, supplied: true, forkAgents);
        var childAgents = new Agents();
        var child = Copy(fork.Game, supplied: true, childAgents);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            var firing = (TriggeredAbility)(stacked ? copy.Game.Services.Stack.Top! : copy.Game.Services.Triggers.WaitingOrDelayed.Single());
            firing.Id.Should().Be(waiting.Id);
            firing.Program.Should().BeAssignableTo<TriggerProgram.FrameProgram>().Which.Frame.Optional.Should().BeTrue();
            firing.ControllerWhenTriggered.Should().BeSameAs(copy.Game.Players[0]);
            firing.Firing.CastSpell.Should().BeNull();
            firing.OptionalPrompt!.Value.Question.Should().Be("Taurean Mauler: put a +1/+1 counter on this creature?");
        }

        var forkAgent = forkAgents.BySeat[live.Alice.Id];
        var childAgent = childAgents.BySeat[live.Alice.Id];
        forkAgent.QueueYesNo(true);
        childAgent.QueueYesNo(false);
        await DriveAsync(child);
        await DriveAsync(fork);
        ((Permanent)fork.State.CardMap[source.InstanceId]).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        ((Permanent)child.State.CardMap[source.InstanceId]).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        childAgent.YesNoAsked.Should().Equal(forkAgent.YesNoAsked);
        forkAgent.YesNoAsked.Should().ContainSingle();
        Fingerprint(live.Game).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnfilteredCastKeepsEachAnnouncedValueAcrossCounterRecastAndNestedForks(bool stacked)
    {
        using var live = Game();
        var source = Bearer(live.Alice, new TriggerDef.SpellCast(TriggerPlayer.You, null), new EffectDef.Draw(QuantityDef.Of(1)));
        live.Place(live.Alice, source);
        source.ChangeController(live.Bob);

        live.SetTurn(live.Alice);
        var other = live.Place(live.Alice, "Ornithopter", ZoneType.Hand);
        (await live.CastAsync(live.Alice, other)).Should().BeTrue();
        live.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
        await live.ResolveAsync();

        live.SetTurn(live.Bob);
        var spell = DefinitionBuild.Build(CardDefinition.Instant("Double X Fixture", "{X}{X}")
            .Spell(static _ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build(), live.Bob);
        live.Place(live.Bob, spell, ZoneType.Hand);
        var stack = live.Services.Stack;
        live.AddMana(live.Bob, "4");
        live.Script(live.Bob).QueueX(2);
        (await live.CastAsync(live.Bob, spell)).Should().BeTrue();
        var original = (Spell)stack.Top!;
        using (live.Game.EnterScope())
        {
            SpellCopier.PushCopyOfTopSpell(stack, original, live.Bob);
            live.Services.Triggers.WaitingOrDelayed.Should().ContainSingle();
            Fx.Counter(stack, (Spell)stack.Top!);
            Fx.Counter(stack, original);
            live.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand);
        }

        live.AddMana(live.Bob, "2");
        live.Script(live.Bob).QueueX(1);
        (await live.CastAsync(live.Bob, spell)).Should().BeTrue();
        using (live.Game.EnterScope()) Fx.Counter(stack, (Spell)stack.Top!);
        using (live.Game.EnterScope()) live.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand);
        live.Script(live.Bob).QueueX(0);
        (await live.CastAsync(live.Bob, spell)).Should().BeTrue();
        using (live.Game.EnterScope()) Fx.Counter(stack, (Spell)stack.Top!);
        Kill(live, source);
        if (stacked) await StackAsync(live);

        Verify(live.Game);
        var fork = Copy(live.Game, supplied: true);
        var child = Copy(fork.Game, supplied: true);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            Verify(copy.Game);
        }

        void Verify(Majik.Core.Game.Game game)
        {
            var waiting = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
            waiting.Should().HaveCount(stacked ? 0 : 1);
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Concat(waiting).ToArray();
            firings.Select(firing => (firing.TriggeringSpellManaValue, firing.Firing.CastX))
                .Should().BeEquivalentTo(new (int?, int?)[] { (4, 2), (2, 1), (0, 0) });
            firings.Should().OnlyContain(firing => firing.ControllerWhenTriggered == game.Players[1]
                && firing.Firing.CastSpell == null && !firing.NamesStackObject);
        }
    }

    // CR 603.4: the fact the cast trigger fixed about the mana spent is the copy's own when it rechecks the "if".
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATreasurePaidCastFiringKeepsItsInterveningIfAndItsValueInForks(bool stacked)
    {
        using var live = Game();
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Creature(Fixture, "", 2, 2).WithAbility(
            new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
                new EffectDef.DealDamage(DamagedPlayers.Opponents, new QuantityDef.TriggeringSpellManaValue()))
            { If = new ConditionDef.TreasureManaSpentOnTriggeringSpell() }), live.Alice);
        live.Place(live.Alice, source);
        live.SetTurn(live.Alice);
        var treasure = (Permanent)TokenFactory.CreateTreasure(live.Alice);
        if (treasure.Zone != ZoneType.Battlefield) live.Place(live.Alice, treasure);
        var mana = treasure.Abilities.OfType<IManaAbility>().First(a => a.ManaGenerated.Green > 0);
        (await live.ActAsync(live.Alice, new PriorityAction.ActivateManaAbility(treasure, mana))).Should().BeTrue();
        live.AddMana(live.Alice, "1");
        (await live.CastAsync(live.Alice, live.Place(live.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var fork = Copy(live.Game, supplied: true);
        var child = Copy(fork.Game, supplied: true);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            await DriveAsync(copy);
            copy.Game.Players.Select(player => player.LifeTotal).Should().Equal(20, 18, 18);
        }

        Fingerprint(live.Game).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACounterThresholdChecksEachForksOwnSourceBeforePlacement(bool stacked)
    {
        using var live = Game();
        var frame = new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
            new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.Charge, 1))
        {
            If = new ConditionDef.SelfHasFewerCounters(CounterType.Charge, 3),
        };
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Artifact(Fixture, "").WithAbility(frame), live.Alice);
        live.Place(live.Alice, source);
        source.Counters.Add(CounterType.Charge, 2);
        live.SetTurn(live.Alice);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, live.Place(live.Alice, "Lightning Bolt", ZoneType.Hand), live.Bob)).Should().BeTrue();
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var fork = Copy(live.Game, supplied: true);
        var child = Copy(fork.Game, supplied: true);
        fork.State.IsComplete.Should().BeTrue();
        child.State.IsComplete.Should().BeTrue();
        using (child.Game.EnterScope()) Of(child.Game, source).Counters.Add(CounterType.Charge, 2);

        await DriveAsync(child);
        await DriveAsync(fork);
        Of(child.Game, source).Counters.Count(CounterType.Charge).Should().Be(4);
        Of(fork.Game, source).Counters.Count(CounterType.Charge).Should().Be(3);
        Fingerprint(live.Game).Should().Be(before);
        await DriveAsync(live);
        source.Counters.Count(CounterType.Charge).Should().Be(3);
    }

    [Fact]
    public async Task AnAdventureUsesItsAnnouncedFaceThroughATaxAndTheCreatureCastFromExile()
    {
        using var game = Game();
        var you = game.Alice;
        game.Place(you, Bearer(you, new TriggerDef.SpellCast(TriggerPlayer.You, null), new EffectDef.Draw(QuantityDef.Of(1))));
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        game.SetTurn(you);
        var giant = game.Place(you, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(you, "2R");
        game.Script(you).QueueTargets([game.Bob]);
        (await game.ActAsync(you, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!)))).Should().BeTrue();
        game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.TriggeringSpellManaValue.Should().Be(2);
        you.ManaPool.Counts.Total.Should().Be(0);
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Exile);
        game.AddMana(you, "2R");
        var way = CastOptions.Candidates(you, game.Context()).Single(option => ReferenceEquals(option.Card, giant));
        (await game.ActAsync(you, new PriorityAction.CastSpell(giant, [], AlternativeCost: way.Alternative))).Should().BeTrue();
        game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.TriggeringSpellManaValue.Should().Be(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MandatoryCastCountersResolveInBothForksWithoutAChoice(bool stacked)
    {
        using var live = Game();
        var source = (Permanent)live.Place(live.Alice, "Managorger Hydra");
        live.SetTurn(live.Carol);
        var spell = live.Place(live.Carol, "Ornithopter", ZoneType.Hand);
        (await live.CastAsync(live.Carol, spell)).Should().BeTrue();
        using (live.Game.EnterScope()) Fx.Counter(live.Services.Stack, (Spell)live.Services.Stack.Top!);
        var waiting = (TriggeredAbility)live.Services.Triggers.WaitingOrDelayed.Single();
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var forkAgents = new Agents();
        var fork = Copy(live.Game, supplied: true, forkAgents);
        var childAgents = new Agents();
        var child = Copy(fork.Game, supplied: true, childAgents);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            var firing = (TriggeredAbility)(stacked ? copy.Game.Services.Stack.Top! : copy.Game.Services.Triggers.WaitingOrDelayed.Single());
            firing.Id.Should().Be(waiting.Id);
            firing.Program.Should().BeAssignableTo<TriggerProgram.FrameProgram>().Which.Frame.Optional.Should().BeFalse();
            firing.ControllerWhenTriggered.Should().BeSameAs(copy.Game.Players[0]);
            firing.OptionalPrompt.Should().BeNull();
            await DriveAsync(copy);
            var bearer = (Permanent)copy.State.CardMap[source.InstanceId];
            bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        }

        forkAgents.BySeat[live.Alice.Id].YesNoAsked.Should().BeEmpty();
        childAgents.BySeat[live.Alice.Id].YesNoAsked.Should().BeEmpty();
        Fingerprint(live.Game).Should().Be(before);
    }

    private static async Task CarriedAsync(string name, Shape shape, bool stacked, bool supplied)
    {
        using var live = Game();
        live.SetTurn(live.Alice);
        var bearer = Bearer(live.Alice, shape.When, shape.Effect, functionsIn: shape.FunctionsIn);
        if (shape.Placed) live.Place(live.Alice, bearer, shape.FunctionsIn);
        await shape.Fire(live, bearer);
        live.Services.Triggers.PendingCount.Should().Be(1, "one firing waits for the stack (CR 603.3)");
        var firing = (TriggeredAbility)live.Services.Triggers.WaitingOrDelayed.Single();
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var ids = live.Services.Stack.GetEntryIds();
        ids.Count.Should().Be(stacked ? 1 : 0);
        var before = Fingerprint(live.Game);
        var outcomeBefore = Outcome(live.Game);

        var fork = Copy(live.Game, supplied);
        var sibling = Copy(live.Game, supplied);
        var child = Copy(fork.Game, supplied);
        var siblingBefore = Fingerprint(sibling.Game);

        foreach (var copy in new[] { fork, sibling, child })
        {
            copy.State.StackCopyIssues.Should().BeEmpty(name);
            copy.State.OccurrenceIssues.Should().BeEmpty(name);
            copy.State.IsComplete.Should().BeTrue();
            copy.Game.Services.Stack.GetEntryIds().Should().Equal(ids, "an entry keeps its id (CR 113.7a)");
            copy.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);
            var carried = (TriggeredAbility)(stacked
                ? copy.Game.Services.Stack.Top!
                : copy.Game.Services.Triggers.WaitingOrDelayed.Single());
            if (shape.When is TriggerDef.BecomesTarget)
            {
                carried.Firing.Player.Should().BeSameAs(copy.Game.Players[2]);
                carried.Firing.TargetingEntry.Should().BeNull();
            }
            if (shape.When is TriggerDef.YourCreatureSubtypeGroupHitsAPlayer)
            {
                carried.TriggeringPlayer.Should().BeSameAs(copy.Game.Players[1]);
                carried.TriggeringAmount.Should().Be(1);
            }
            if (shape.When is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreaturesHitAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer)
                carried.TriggeringPlayer.Should().BeSameAs(copy.Game.Players[1], "the player hit is this firing's (CR 510.2)");
            if (shape.When is TriggerDef.AttachedCreatureHitsAPlayer)
            {
                carried.TriggeringPlayer.Should().BeSameAs(copy.Game.Players[1]);
                carried.TriggeringAmount.Should().Be(3);
                ((Permanent)carried.Source).AttachedTo.Should().BeSameAs(Of(copy.Game, bearer.AttachedTo!));
            }
            if (shape.When is TriggerDef.FirstAttacksSelf)
                carried.TriggeringAttack!.Attacked.Should().BeSameAs(copy.Game.Players[1]);
            if (shape.When is TriggerDef.EnchantedCreatureControllersUpkeep)
            {
                carried.TriggeringPlayer.Should().BeSameAs(copy.Game.Players[2]);
                carried.TriggeringObject!.Card.Should().BeSameAs(Of(copy.Game, bearer.AttachedTo!));
            }
            if (shape.When is TriggerDef.SpellCastFromHand)
                carried.TriggeringAmount.Should().Be(firing.TriggeringAmount);
            if (shape.When is TriggerDef.SuspendEvent)
            {
                carried.TriggeringObject!.Card.Should().BeSameAs(carried.Source);
                carried.TriggeringObject.Object.Should().Be(bearer.Ref);
                carried.TriggeringPlayer.Should().BeSameAs(copy.Game.Players[0]);
            }
            else carried.ControllerWhenTriggered.Should().BeSameAs(copy.Game.Players[0]);
            // The firing is the one it was: the same identity, the same controller, none of the copy's own.
            (carried.Id, carried.Timestamp, carried.ReplayTriggerSlot).Should().Be((firing.Id, firing.Timestamp, firing.ReplayTriggerSlot));
            carried.Controller.Should().BeSameAs(copy.Game.Players[0]);
            ((Card)carried.Source).InstanceId.Should().Be(((Card)firing.Source).InstanceId);
            carried.Source.Should().NotBeSameAs(firing.Source, "the copy holds its own card");
            carried.Should().NotBeSameAs(firing);
            Outcome(copy.Game).Should().Be(outcomeBefore);
        }

        await DriveAsync(fork);
        var resolvedInTheCopy = Outcome(fork.Game);
        resolvedInTheCopy.Should().NotBe(outcomeBefore, "the copy resolved it");
        if (shape.When is TriggerDef.AttachedCreatureHitsAPlayer)
            fork.Game.Players[0].Zones.Battlefield.CardsView.Count(card => card is Permanent { IsToken: true, Name: "Saproling Token" })
                .Should().Be(3);
        fork.Game.Services.Stack.Count.Should().Be(0);
        fork.Game.Services.Triggers.PendingCount.Should().Be(0);
        Fingerprint(live.Game).Should().Be(before, "what a copy does is its own");
        Fingerprint(sibling.Game).Should().Be(siblingBefore);
        Outcome(child.Game).Should().Be(outcomeBefore);

        await DriveAsync(child);
        Outcome(child.Game).Should().Be(resolvedInTheCopy);

        await DriveAsync(live);
        Outcome(live.Game).Should().Be(resolvedInTheCopy, "the copy resolved it as the game does");
        await DriveAsync(sibling);
        Outcome(sibling.Game).Should().Be(resolvedInTheCopy);
    }

    [Theory] // CR 603.3a: "you" is the controller as it triggered; a later change of control does not change who it was for.
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ATakenSource_DoesNotChangeWhoTheFiringWasFor(bool stacked, bool supplied)
    {
        using var live = Game();
        var bearer = Bearer(live.Alice, new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(3)));
        live.Enter(live.Alice, bearer);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        using (live.Game.EnterScope()) live.Services.Effects.Register(ControlEffects.Gain(bearer, live.Bob));
        bearer.Controller.Should().BeSameAs(live.Bob);
        var lives = live.Players.Select(p => p.LifeTotal).ToArray();

        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        await DriveAsync(fork);
        fork.Game.Players.Select(p => p.LifeTotal).Should().Equal(lives[0] + 3, lives[1], lives[2]);
        await DriveAsync(live);
        live.Players.Select(p => p.LifeTotal).Should().Equal(lives[0] + 3, lives[1], lives[2]);
    }

    [Theory] // CR 400.7, 113.7a, 608.2h: the source left and came back, so it is another object and gets nothing.
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceThatLeftAndReturned_IsNotBuffedByItsOldFiring(bool supplied)
    {
        using var live = Game();
        var bearer = Bearer(live.Alice, new TriggerDef.AttacksSelf(), Pump(3, 3));
        live.Place(live.Alice, bearer);
        await Evaluate(live, new CreatureAttacksEvent(bearer, live.Bob));
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var old = bearer.Ref;
        live.Leave(bearer, ZoneType.Hand);
        using (live.Game.EnterScope()) live.Services.Zones.MoveCard(bearer, ZoneType.Hand, ZoneType.Battlefield, live.Alice);
        bearer.Ref.Should().NotBe(old);
        live.Services.Stack.Count.Should().Be(1);

        var fork = Copy(live.Game, supplied);
        fork.State.StackCopyIssues.Should().BeEmpty();
        await DriveAsync(fork);
        Outcome(fork.Game).Should().Contain("Frame Bearer:2", "the old firing does not buff the new object");
        await DriveAsync(live);
        Outcome(live.Game).Should().Be(Outcome(fork.Game));
    }

    [Theory] // CR 707.2: a copy of the bearer has its own ability and its own firing; forking copies none (CR 707.10).
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenCopyOfTheBearer_HasItsOwnFiring(bool supplied)
    {
        using var live = Game();
        var bearer = Bearer(live.Alice, new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        live.Enter(live.Alice, bearer);
        using (live.Game.EnterScope()) TokenFactory.CreateCopies(bearer, live.Bob, 1, live.Services.Zones);
        live.Services.Triggers.PendingCount.Should().Be(2);
        var waiting = live.Services.Triggers.WaitingOrDelayed.Select(t => t.Id).ToArray();
        waiting.Distinct().Should().HaveCount(2);

        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        fork.Game.Services.Triggers.WaitingOrDelayed.Select(t => t.Id).Should().Equal(waiting);
        await DriveAsync(fork);
        fork.Game.Players.Select(p => p.LifeTotal).Should().Equal(live.Alice.LifeTotal + 1, live.Bob.LifeTotal + 1, live.Carol.LifeTotal);
        await DriveAsync(live);
        Outcome(live.Game).Should().Be(Outcome(fork.Game));
    }

    // CR 603.12: the fired program is a real paid resolution, never an ability installed on the bearer.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AResolutionCreatedFrameCarriesItsPaidAmountAndExactDepartedSource(bool stacked, bool supplied)
    {
        using var live = Game();
        var (source, firing) = await ReflexiveFrameGame.PayAndCreateAsync(live);
        if (stacked)
        {
            live.Script(live.Alice).QueueTargets([live.Carol]);
            await StackAsync(live);
        }
        var before = Fingerprint(live.Game);
        var ids = live.Services.Stack.GetEntryIds();
        var first = Copy(live.Game, supplied);
        var answers = new Agents();
        var child = Copy(first.Game, supplied, answers);
        var original = child.Game.Players[0];
        var target = child.Game.Players[2];

        child.State.IsComplete.Should().BeTrue();
        child.Game.Services.Stack.GetEntryIds().Should().Equal(ids);
        var restored = (TriggeredAbility)(stacked
            ? child.Game.Services.Stack.Top! : child.Game.Services.Triggers.WaitingOrDelayed.Single());
        restored.IsReflexive.Should().BeTrue();
        (restored.Id, restored.SourceObject, restored.ReplayTriggerSlot)
            .Should().Be((firing.Id, firing.SourceObject, firing.ReplayTriggerSlot));
        restored.Source.Should().BeSameAs(child.State.CardMap[source.InstanceId]);
        restored.ControllerWhenTriggered.Should().BeSameAs(original);
        if (stacked) restored.ChosenTargets.SelectMany(slot => slot).Should().Equal(target);
        else answers.BySeat[original.Id].QueueTargets([target]);

        await DriveAsync(child);
        target.LifeTotal.Should().Be(18);
        original.ManaPool.IsEmpty.Should().BeTrue();
        answers.BySeat[original.Id].YesNoAsked.Should().BeEmpty("the creator already paid");
        first.Game.Players[2].LifeTotal.Should().Be(20);
        Fingerprint(live.Game).Should().Be(before);
    }

    [Fact]
    public void APrintedFrameCannotInstallAResolutionCreatedTrigger()
    {
        using var game = Game();
        var build = () => Bearer(game.Alice, new TriggerDef.Reflexive(), new EffectDef.Draw(QuantityDef.Of(1)));
        build.Should().Throw<InvalidOperationException>().WithMessage("*resolving instruction creates a reflexive firing*");
    }

    [Fact] // A new shape of frame gets a fork case here before it is carried by anything else.
    public void EveryShapeOfTrigger_HasAForkCaseHere()
    {
        var shapes = typeof(TriggerDef).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(TriggerDef).IsAssignableFrom(type)).Select(type => type.Name);
        shapes.Should().BeEquivalentTo(Shapes.Keys.Append(nameof(TriggerDef.Reflexive)));
    }

    /// <summary>The seats put what waits on the stack as the game does, choosing the targets (CR 603.3d).</summary>
    private static async Task StackAsync(TestGame live)
    {
        using var scope = live.Game.EnterScope();
        await live.Services.Triggers.PutPendingTriggersOnStackAsync(live.Alice,
            live.Players.ToDictionary(player => player, player => (IPlayerAgent)live.Script(player)), live.Context());
    }

    private static Permanent TargetedBearer(Player owner, int min = 1, int max = 1) =>
        Bearer(owner, new TriggerDef.EntersSelf(), new EffectDef.ModifyPt(new Affected.Target(0),
            new QuantityDef.Fixed(2), new QuantityDef.Fixed(2), DurationDef.UntilEndOfTurn),
            Seq.Of(TargetSpec.Target("target creature", min, max)));

    private static Permanent Of(Majik.Core.Game.Game game, Permanent original) =>
        (Permanent)game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).Single(card => card.InstanceId == original.InstanceId);

    private static int PowerOf(Majik.Core.Game.Game game, Permanent original)
    {
        using var scope = game.EnterScope();
        return Of(game, original).GetEffectivePower();
    }

    // #6296. A hand-written factory must carry the same program as the printed line (CR 603.3).
    [Theory]
    [InlineData("Adventuring Gear", 4)]
    [InlineData("Dauntless Veteran", 3)]
    [InlineData("Honored Crop-Captain", 3)]
    [InlineData("Oliphaunt", 4)]
    public async Task FactoryTrigger_ResolvesInBothCopiesAndInTheGame(string name, int power)
    {
        using var live = Game();
        live.SetTurn(live.Alice);
        var source = (Permanent)live.Place(live.Alice, name);
        var bears = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        if (name == "Adventuring Gear")
        {
            source.AttachTo(bears);
            live.Enter(live.Alice, "Forest");
        }
        else
        {
            LiveAttack.Declare(live.Alice, live.Bob, source, bears);
            await Evaluate(live, new CreatureAttacksEvent(source, live.Bob));
        }

        Assert.Equal(1, live.Services.Triggers.PendingCount);
        var agents = new Agents();
        var waiting = Copy(live.Game, supplied: true, agents);
        if (name == "Oliphaunt")
        {
            live.Script(live.Alice).QueueTargets([bears]);
            agents.BySeat[waiting.Game.Players[0].Id].QueueTargets([Of(waiting.Game, bears)]);
        }
        await StackAsync(live);
        Assert.Equal(1, live.Services.Stack.Count);
        var stacked = Copy(live.Game, supplied: true);
        var before = Fingerprint(live.Game);
        foreach (var copy in new[] { waiting, stacked })
        {
            copy.State.StackCopyIssues.Should().BeEmpty();
            copy.State.OccurrenceIssues.Should().BeEmpty();
            await DriveAsync(copy);
            Assert.Equal(power, PowerOf(copy.Game, bears));
            Assert.Equal(before, Fingerprint(live.Game));
        }
        await DriveAsync(live);
        Assert.Equal(power, PowerOf(live.Game, bears));
    }

    // CR 603.3a, 603.3d, 608.2b. The shared selector reads the controller in the game resolving
    // the firing. Only the child loses the chosen creature, so only its trigger has no legal target.
    [Fact]
    public async Task YourCreature_IsRecheckedInTheForkThatChangedControl()
    {
        using var live = Game();
        live.Place(live.Alice, "Eidolon of Inspiration");
        var bears = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([bears]);
        await Evaluate(live, new StepStartedEvent(StepStateType.BeginningOfCombat, live.Alice));
        await StackAsync(live);

        var fork = Copy(live.Game, supplied: true);
        var child = Copy(fork.Game, supplied: true);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            var firing = Assert.IsType<TriggeredAbility>(copy.Game.Services.Stack.Top);
            Assert.Same(Of(copy.Game, bears), Assert.Single(Assert.Single(firing.ChosenTargets)));
        }
        using (child.Game.EnterScope())
            child.Game.Services.Effects.Register(ControlEffects.Gain(Of(child.Game, bears), child.Game.Players[1]));
        await DriveAsync(child);
        Assert.Same(child.Game.Players[1], Of(child.Game, bears).Controller);
        Assert.Equal(2, PowerOf(child.Game, bears));
        await DriveAsync(fork);
        Assert.Equal(4, PowerOf(fork.Game, bears));
        Assert.Equal(2, PowerOf(live.Game, bears));
        await DriveAsync(live);
        Assert.Equal(4, PowerOf(live.Game, bears));
    }

    [Theory] // CR 603.3d, 115.1, 400.7: a target chosen as it went on the stack is kept, and not asked for again.
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStackedTarget_IsKeptAsTheObjectItWas_AndNotAskedAgain(bool supplied)
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([victim]);
        live.Enter(live.Alice, TargetedBearer(live.Alice));
        await StackAsync(live);
        var before = Fingerprint(live.Game);

        var agents = new Agents();
        var fork = Copy(live.Game, supplied, agents);
        var child = Copy(fork.Game, supplied);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            var held = ((TriggeredAbility)copy.Game.Services.Stack.Top!).HeldTargetsForChange.Slots.Single().Single();
            held.Chosen.Should().BeSameAs(Of(copy.Game, victim), "the copy's own object, never the live one");
            held.Object.Should().Be(victim.Ref);
        }

        await DriveAsync(fork);
        PowerOf(fork.Game, victim).Should().Be(4);
        agents.BySeat.Values.Sum(agent => agent.TargetRequestsSeen.Count).Should().Be(0, "no second target prompt");
        PowerOf(child.Game, victim).Should().Be(2);
        Fingerprint(live.Game).Should().Be(before);
        await DriveAsync(live);
        PowerOf(live.Game, victim).Should().Be(4);
    }

    [Theory] // CR 603.3d: a firing still waiting has no target yet; the copy's seat chooses it as the firing goes on the stack.
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingTarget_IsChosenByTheCopy_NotTheGameItWasCopiedFrom(bool supplied)
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        live.Enter(live.Alice, TargetedBearer(live.Alice));
        var agents = new Agents();
        var fork = Copy(live.Game, supplied, agents);
        fork.State.IsComplete.Should().BeTrue();
        agents.BySeat[fork.Game.Players[0].Id].QueueTargets([Of(fork.Game, victim)]);

        await DriveAsync(fork);
        PowerOf(fork.Game, victim).Should().Be(4);
        agents.BySeat[fork.Game.Players[0].Id].TargetRequestsSeen.Should().ContainSingle();
        live.Script(live.Alice).TargetRequestsSeen.Should().BeEmpty("the live seat was not asked");
        PowerOf(live.Game, victim).Should().Be(2);
    }

    public static IEnumerable<object[]> CounterEvents() =>
        from pair in new[] { ("Bond Beetle", "enters"), ("Seven-Tail Mentor", "enters"), ("Seven-Tail Mentor", "dies"),
            ("Haazda Vigilante", "enters"), ("Haazda Vigilante", "attacks") }
        from stacked in new[] { false, true }
        from supplied in new[] { false, true }
        select new object[] { pair.Item1, pair.Item2, stacked, supplied };

    [Theory] // CR 603.3d, 400.7. Both events of a printed line keep their own chosen target.
    [MemberData(nameof(CounterEvents))]
    public async Task EntryCounter_ChoosesOnlyWhileWaitingAndResolvesOnTheCopiesOwnTarget(
        string name, string occurrence, bool stacked, bool supplied)
    {
        using var live = Game();
        var bears = (Permanent)live.Place(name == "Bond Beetle" ? live.Bob : live.Alice, "Grizzly Bears");
        var other = (Permanent)live.Place(name == "Bond Beetle" ? live.Carol : live.Alice, "Llanowar Elves");
        live.Script(live.Alice).QueueTargets([bears]);
        if (occurrence == "enters") live.Enter(live.Alice, name);
        else
        {
            var source = (Permanent)live.Place(live.Alice, name);
            if (occurrence == "dies") Kill(live, source);
            else await Evaluate(live, new CreatureAttacksEvent(source, live.Bob));
        }
        var firing = Assert.IsType<TriggeredAbility>(live.Services.Triggers.WaitingOrDelayed.Single());
        firing.Program.Should().BeOfType<TriggerProgram.FrameProgram>();
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);
        var agents = new Agents();
        var fork = Copy(live.Game, supplied, agents);
        fork.State.IsComplete.Should().BeTrue();
        var agent = agents.BySeat[live.Alice.Id];
        var copiedBears = Of(fork.Game, bears);
        var copiedOther = Of(fork.Game, other);
        if (!stacked) agent.QueueTargets([copiedOther]);
        await DriveAsync(fork);
        agent.TargetRequestsSeen.Should().HaveCount(stacked ? 0 : 1);
        Count(copiedBears).Should().Be(stacked ? 1 : 0);
        Count(copiedOther).Should().Be(stacked ? 0 : 1);
        Fingerprint(live.Game).Should().Be(before);
        await DriveAsync(live);
        Count(bears).Should().Be(1);
        Count(other).Should().Be(0);
        Count(copiedOther).Should().Be(stacked ? 0 : 1);

        static int Count(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);
    }

    [Theory] // CR 400.7, 608.2b: a target that has since changed object stays illegal in the copy, as in the game.
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABlinkedTarget_StaysIllegal(bool supplied)
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([victim]);
        live.Enter(live.Alice, TargetedBearer(live.Alice));
        await StackAsync(live);
        live.Leave(victim, ZoneType.Hand);
        using (live.Game.EnterScope()) live.Services.Zones.MoveCard(victim, ZoneType.Hand, ZoneType.Battlefield, live.Bob);

        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        await DriveAsync(fork);
        PowerOf(fork.Game, victim).Should().Be(2, "the object that was targeted is gone (CR 400.7)");
        await DriveAsync(live);
        PowerOf(live.Game, victim).Should().Be(2);
    }

    [Theory] // CR 601.2c, 603.3d: "up to one" with none chosen keeps its empty slot, and asks nothing.
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptyTargetSlot_IsKept(bool supplied)
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([]);
        live.Enter(live.Alice, TargetedBearer(live.Alice, min: 0));
        await StackAsync(live);
        var agents = new Agents();
        var fork = Copy(live.Game, supplied, agents);
        fork.State.IsComplete.Should().BeTrue();
        ((TriggeredAbility)fork.Game.Services.Stack.Top!).HeldTargetsForChange.Slots.Should().ContainSingle().Which.Should().BeEmpty();

        await DriveAsync(fork);
        PowerOf(fork.Game, victim).Should().Be(2);
        agents.BySeat.Values.Sum(agent => agent.TargetRequestsSeen.Count).Should().Be(0);
    }

    [Theory] // The frame is the program, nothing more: a prompt or limit another builder added is not invented in the copy.
    [InlineData(false)]
    [InlineData(true)]
    public void AFrameAbilityWithAnOptionalPrompt_IsReportedNotDropped(bool stacked)
    {
        using var live = Game();
        var bearer = Bearer(live.Alice, new TriggerDef.AttacksSelf(), Pump(1, 1));
        live.Place(live.Alice, bearer);
        bearer.Abilities.OfType<TriggeredAbility>().Single().MakeOptional(new OptionalTriggerPrompt("Pump it?", BotIntent.None));
        live.Services.Triggers.EvaluateTriggers(new CreatureAttacksEvent(bearer, live.Bob));
        var firing = live.Services.Triggers.WaitingOrDelayed.Single();
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        var copy = Copy(live.Game, supplied: true);
        copy.State.IsComplete.Should().BeFalse();
        if (stacked)
            copy.State.StackCopyIssues.Should().ContainSingle().Which.Reasons.Should().Be(StackCopyReason.UnsupportedTrigger);
        else
            copy.State.OccurrenceIssues.Should().ContainSingle().Which.Should().Be(new TriggerOccurrenceIssue(
                TriggerOccurrenceLocation.Waiting, 0, firing.Id, null, StackCopyReason.UnsupportedTrigger));
    }

    [Theory]
    [InlineData("prompt")]
    [InlineData("limit")]
    [InlineData("mode")]
    [InlineData("division")]
    [InlineData("if")]
    [InlineData("extra slot")]
    [InlineData("grant")]
    public void AFrameWithUnsupportedChoices_CannotFallBackToAnOlderMarker(string change)
    {
        using var live = Game();
        var card = live.Place(live.Alice, "Grizzly Bears");
        var frame = new TriggeredAbilityDef(change == "grant" ? new TriggerDef.AttacksSelf() : new TriggerDef.DiesSelf(),
            new EffectDef.Draw(new QuantityDef.Fixed(1)));
        var ability = frame.Build(card, live.Alice);
        if (change is "limit" or "if")
            ability = new TriggeredAbility(card, live.Alice, ability.Condition, effects: ability.Effects,
                interveningIf: change == "if" ? () => true : null)
            {
                Program = ability.Program,
                OnceEachTurnLine = change == "limit" ? "Once per turn" : null,
            };
        if (change == "grant") ability.GrantedByConditionalSelfGrant = true;
        if (change is "prompt" or "grant") ability.MakeOptional(new OptionalTriggerPrompt("Draw?", BotIntent.None));
        if (change == "mode") ability.SetChosenModes([1]);
        if (change == "division") ability.SetChosenDamageDivision([new(live.Bob, 0, 1)]);
        if (change == "extra slot") ability.SetChosenTargets([[live.Bob]]);

        live.Services.Triggers.EnqueuePending(ability);
        foreach (var supplied in new[] { false, true })
            Copy(live.Game, supplied).State.OccurrenceIssues.Should().ContainSingle().Which.Reasons
                .Should().Be(StackCopyReason.UnsupportedTrigger);
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        foreach (var supplied in new[] { false, true })
            Copy(live.Game, supplied).State.StackCopyIssues.Should().ContainSingle().Which.Reasons
                .Should().Be(StackCopyReason.UnsupportedTrigger);
    }

    [Theory]
    [InlineData("missing slot")]
    [InlineData("empty required slot")]
    [InlineData("too many")]
    [InlineData("stack")]
    [InlineData("foreign card")]
    public void AStackedFrame_ReportsTargetsItCannotCarry(string choice)
    {
        using var live = Game();
        var card = TargetedBearer(live.Alice);
        live.Place(live.Alice, card);
        var ability = card.Abilities.OfType<TriggeredAbility>().Single();
        if (choice == "empty required slot") ability.SetChosenTargets([[]]);
        if (choice == "too many") ability.SetChosenTargets([[card, live.Place(live.Bob, "Grizzly Bears")]]);
        if (choice == "stack") ability.SetChosenTargets([[new Majik.Core.Stack.StackEntry(ability, Guid.NewGuid())]]);
        if (choice == "foreign card")
            ability.SetChosenTargets([[new Creature("Visitor", "", 2, 2) { Owner = live.Carol.CloneEmpty() }]]);
        live.Services.Stack.Push(ability);
        foreach (var supplied in new[] { false, true })
        {
            var copy = Copy(live.Game, supplied);
            copy.State.StackCopyIssues.Should().ContainSingle().Which.Reasons.Should().Be(
                choice is "stack" or "foreign card" ? StackCopyReason.UnmappedOperand : StackCopyReason.UnsupportedTrigger);
            copy.Game.Services.Stack.Count.Should().Be(0);
        }
    }

    [Fact]
    public void AFrameCarriesItsOwnSeatsAndSlotsInOrder()
    {
        using var live = Game();
        var card = live.Place(live.Alice, "Grizzly Bears");
        var frame = new TriggeredAbilityDef(new TriggerDef.AttacksSelf(), Pump(1, 1),
            Seq.Of(TargetSpec.Target("up to one target creature", 0), TargetSpec.Target("target player", 1, 2)));
        var ability = frame.Build(card, live.Alice);
        ability.SetChosenTargets([[], [live.Carol, live.Bob]]);
        live.Services.Stack.Push(ability);
        var copy = Copy(live.Game, supplied: false);
        var carried = (TriggeredAbility)copy.Game.Services.Stack.Top!;
        carried.ChosenTargets[0].Should().BeEmpty();
        carried.ChosenTargets[1][0].Should().BeSameAs(copy.State.PlayerFor(live.Carol));
        carried.ChosenTargets[1][1].Should().BeSameAs(copy.State.PlayerFor(live.Bob));
        // Same id as Carol, but the player belongs to the first copy.
        ability.SetChosenTargets([[], [copy.State.PlayerFor(live.Carol), live.Bob]]);
        Copy(live.Game, supplied: true).State.StackCopyIssues.Should().ContainSingle().Which.Reasons
            .Should().Be(StackCopyReason.UnmappedOperand);
        ability.SetChosenTargets([[card], [live.Alice]]);
        carried.ChosenTargets[0].Should().BeEmpty();
        carried.ChosenTargets[1].Should().HaveCount(2);
        carried.SetChosenTargets([[], [copy.State.PlayerFor(live.Bob)]]);
        ability.ChosenTargets[0].Single().Should().BeSameAs(card);
        ability.ChosenTargets[1].Single().Should().BeSameAs(live.Alice);
    }

    [Fact]
    public async Task AWaitingFiringDoesNotInheritTheCounteredFiringsTarget()
    {
        using var live = Game();
        var card = Bearer(live.Alice, new TriggerDef.AttacksSelf(), Pump(1, 1), Seq.Of(TargetSpec.Creature()));
        live.Place(live.Alice, card);
        var victim = live.Place(live.Carol, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([victim]);
        await Evaluate(live, new CreatureAttacksEvent(card, live.Bob));
        await StackAsync(live);
        var first = (TriggeredAbility)live.Services.Stack.Top!;
        first.ChosenTargets.Single().Single().Should().BeSameAs(victim);
        live.Services.Stack.Remove(first).Should().BeTrue();
        await Evaluate(live, new CreatureAttacksEvent(card, live.Bob));
        var (copy, state) = GameBuilder.BuildCopy(live.Players, live.Services.Stack);
        state.IsComplete.Should().BeTrue("the next firing has yet to choose a target");
        ((TriggeredAbility)copy.Services.Triggers.WaitingOrDelayed.Single()).ChosenTargets.Should().BeEmpty();
    }

    [Fact] // The program is shared, and it is data.
    public void AFrameProgramIsTheFrame_ThatEveryCopyShares()
    {
        using var game = Game();
        var frame = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(1)));
        var ability = frame.Build(game.Place(game.Alice, "Grizzly Bears"), game.Alice);
        ability.Program.Should().Be(TriggerProgram.OfFrame(frame));
        ability.NewFiring().Program.Should().BeSameAs(ability.Program);
        SimRebinder.IsLeaf(typeof(TriggerProgram.FrameProgram)).Should().BeTrue("every copy of a game shares it");
        TriggerProgram.OfFrame(frame).CanBuild.Should().BeTrue();
    }
}
