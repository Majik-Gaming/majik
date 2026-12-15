using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6048 — whether a firing goes into a copy of the game is decided in one place
/// (<see cref="TriggerProgram.Select"/>): what each older marker allowed is unchanged, and a program
/// adds to it. A restored firing takes the identity it had and allocates none (CR 113.7a, 603.3).
/// </summary>
// The theories take the site and carry as numbers (TriggerSite, TriggerCarry are internal).
public sealed class TriggerProgramTests
{
    private sealed class RulesCondition : ICopiableRulesTrigger
    {
        public Type EventType => typeof(GameEvent);
        public bool Matches(GameEvent e, ITriggeredAbility ability) => false;
    }

    private sealed class PlainCondition : ITriggerCondition
    {
        public Type EventType => typeof(GameEvent);
        public bool Matches(GameEvent e, ITriggeredAbility ability) => false;
    }

    private static TriggeredAbility Trigger(TestGame game, ITriggerCondition condition, bool rebindStackEntry = false) =>
        new(game.Place(game.Alice, "Grizzly Bears"), game.Alice, condition) { RebindStackEntry = rebindStackEntry };

    [Theory] // Before: an inherent rules trigger goes on every route; the flag only with a supplied stack.
    [InlineData(0, 1, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 0)]
    public void TheOlderMarkersAllowWhatTheyAllowedBefore(int where, int onRules, int onFlag)
    {
        var (site, rules, flagged) = ((TriggerSite)where, (TriggerCarry)onRules, (TriggerCarry)onFlag);
        using var game = new TestGame();
        TriggerProgram.Select(Trigger(game, new RulesCondition()), site).Should().Be(rules);
        TriggerProgram.Select(Trigger(game, new PlainCondition(), rebindStackEntry: true), site).Should().Be(flagged);
        TriggerProgram.Select(Trigger(game, new PlainCondition()), site).Should().Be(TriggerCarry.Unsupported);
    }

    [Theory] // A grant that holds a firing waiting keeps it waiting only.
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    public void AConditionalSelfGrantHoldsAWaitingFiringOnly(int where, int onGrant)
    {
        var (site, expected) = ((TriggerSite)where, (TriggerCarry)onGrant);
        using var game = new TestGame();
        var granted = Trigger(game, new PlainCondition());
        granted.GrantedByConditionalSelfGrant = true;
        TriggerProgram.Select(granted, site).Should().Be(expected);
    }

    [Theory] // The program is selected on every route, waiting and stacked alike.
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void MeleeIsBuiltOnEveryRoute(int where)
    {
        var site = (TriggerSite)where;
        using var game = new TestGame();
        var melee = Melee.Build((Permanent)game.Place(game.Alice, "Wings of the Guard"), game.Alice);
        melee.Program.Should().Be(TriggerProgram.OfKeyword("Melee"));
        TriggerProgram.Select(melee, site).Should().Be(TriggerCarry.Build);
    }

    [Theory] // The program is not the whole ability: nothing of what it adds is invented.
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AProgramWithAnOptionalPromptOrALimitIsNotBuilt(int where)
    {
        var site = (TriggerSite)where;
        using var game = new TestGame();
        var wings = (Permanent)game.Place(game.Alice, "Wings of the Guard");
        var optional = Melee.Build(wings, game.Alice);
        optional.MakeOptional(new OptionalTriggerPrompt("Keep it?", BotIntent.None));
        TriggerProgram.Select(optional, site).Should().Be(TriggerCarry.Unsupported);

        var chosen = Melee.Build(wings, game.Alice);
        chosen.SetChosenTargets([[game.Bob]]);
        TriggerProgram.Select(chosen, site).Should().Be(TriggerCarry.Unsupported);

        var modal = Melee.Build(wings, game.Alice);
        modal.SetChosenModes([1]);
        TriggerProgram.Select(modal, site).Should().Be(TriggerCarry.Unsupported);
    }

    [Theory] // A frame holds exactly the targets its program builds: more or fewer is not the program.
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AFrameIsBuiltWithItsOwnTargetsOnly(int where)
    {
        var site = (TriggerSite)where;
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var frame = new global::Majik.Core.Definitions.TriggeredAbilityDef(new global::Majik.Core.Definitions.TriggerDef.EntersSelf(),
            new global::Majik.Core.Definitions.EffectDef.GainLife(new global::Majik.Core.Definitions.QuantityDef.Fixed(1)));
        var targeted = new global::Majik.Core.Definitions.TriggeredAbilityDef(new global::Majik.Core.Definitions.TriggerDef.EntersSelf(),
            new global::Majik.Core.Definitions.EffectDef.ModifyPt(new global::Majik.Core.Definitions.Affected.Target(0), new global::Majik.Core.Definitions.QuantityDef.Fixed(1),
                new global::Majik.Core.Definitions.QuantityDef.Fixed(1), global::Majik.Core.Layers.DurationDef.UntilEndOfTurn),
            global::Majik.Core.Definitions.Seq.Of(global::Majik.Core.Targeting.TargetSpec.Creature()));

        var plain = frame.Build(bears, game.Alice);
        TriggerProgram.Select(plain, site).Should().Be(TriggerCarry.Build);
        plain.SetChosenTargets([[game.Bob]]);
        TriggerProgram.Select(plain, site).Should().Be(TriggerCarry.Unsupported, "the program builds no target");

        var asked = targeted.Build(bears, game.Alice);
        TriggerProgram.Select(asked, site).Should().Be(site == TriggerSite.Waiting
            ? TriggerCarry.Build : TriggerCarry.Unsupported, "a stacked firing must already have chosen");
        asked.SetChosenTargets([[bears]]);
        TriggerProgram.Select(asked, site).Should().Be(TriggerCarry.Build);
        asked.SetChosenTargets([[bears], [bears]]);
        TriggerProgram.Select(asked, site).Should().Be(TriggerCarry.Unsupported, "more targets than the program has");

        var modal = frame.Build(bears, game.Alice);
        modal.SetChosenModes([1]);
        TriggerProgram.Select(modal, site).Should().Be(TriggerCarry.Unsupported);
    }

    [Fact] // The origin names a builder and a parameter, never an object of any game.
    public void ThePlanKeepsTheOriginAsDataEverywhereTheAbilityGoes()
    {
        using var game = new TestGame();
        var wings = (Permanent)game.Place(game.Alice, "Wings of the Guard");
        var melee = Melee.Build(wings, game.Alice);
        melee.NewFiring().Program.Should().BeSameAs(melee.Program);
        melee.RebindTo(wings, game.Alice).Program.Should().BeSameAs(melee.Program);
        SimRebinder.IsLeaf(typeof(TriggerProgram)).Should().BeTrue("every copy of a game shares it");
    }

    [Fact] // A firing's values belong to the event, including a zero and a permanent that has since left.
    public void ImportMapsTheEntireFiringAndReportsMissingOperands()
    {
        using var game = new TestGame(carol: new());
        var wings = (Permanent)game.Place(game.Alice, "Wings of the Guard");
        var walker = game.Place(game.Carol, new Planeswalker("Fixture walker", "", 4));
        var old = walker.Ref;
        var trigger = Melee.Build(wings, game.Alice);
        trigger.RestoreFiring(new(game.Bob, new(walker, old), 0, new(game.Carol, walker, old),
            CastX: 0, PreviousMonarch: game.Carol, Objects: [new(wings, wings.Ref), new(walker, old)]));
        game.Services.Stack.Push(trigger);
        game.Leave(walker, Majik.Core.Zones.ZoneType.Graveyard);

        var (copy, state) = GameBuilder.BuildCopy(game.Players, game.Services.Stack);
        var restored = ((TriggeredAbility)copy.Services.Stack.Top!).Firing;
        var local = state.CardMap[walker.InstanceId];
        restored.Player.Should().BeSameAs(state.PlayerFor(game.Bob));
        restored.PreviousMonarch.Should().BeSameAs(state.PlayerFor(game.Carol));
        (restored.Amount, restored.CastX).Should().Be((0, 0));
        restored.Object!.Card.Should().BeSameAs(local);
        restored.Objects!.Select(t => t.Card).Should().Equal((Card)state.CardMap[wings.InstanceId], (Card)local);
        restored.Attack!.Attacked.Should().BeSameAs(local);
        restored.Attack.AttackedObject.Should().Be(old);
        restored.Attack.Defender.Should().BeNull();

        var (_, partial) = GameBuilder.BuildCopy([game.Alice, game.Bob], game.Services.Stack);
        partial.StackCopyIssues.Should().ContainSingle().Which.Reasons.Should().Be(StackCopyReason.UnmappedOperand);
        trigger.SetChosenTargets([[game.Bob]]);
        var (_, targeted) = GameBuilder.BuildCopy(game.Players, game.Services.Stack);
        targeted.StackCopyIssues.Should().ContainSingle().Which.Reasons.Should().Be(StackCopyReason.UnsupportedTrigger);
    }

    [Theory] // CR 113.7a — the copy's firing is the one it was, and takes nothing from the copy's own sequences.
    [InlineData(false)]
    [InlineData(true)]
    public void ARestoredFiringTakesItsIdentityAndAllocatesNone(bool frame)
    {
        using var game = new TestGame();
        var wings = (Permanent)game.Place(game.Alice, "Wings of the Guard");
        var ids = new DeterministicIdSource(7);
        var next = new DeterministicIdSource(7).NextId();
        var (id, stamp, slot) = (Guid.NewGuid(), new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc), 6);
        var slotsBefore = wings.NextReplayTriggerSlot();

        var program = frame
            ? TriggerProgram.OfFrame(new global::Majik.Core.Definitions.TriggeredAbilityDef(
                new global::Majik.Core.Definitions.TriggerDef.DiesSelf(),
                new global::Majik.Core.Definitions.EffectDef.Draw(new global::Majik.Core.Definitions.QuantityDef.Fixed(1))))
            : TriggerProgram.OfKeyword("Melee");
        var clock = new LogicalClock();
        TriggeredAbility restored, ordinary;
        using (DeterministicIdScope.Push(ids))
        using (LogicalClockScope.Push(clock))
        {
            restored = program.Build(wings, game.Alice, new TriggerIdentity(id, stamp, slot));
            clock.NextOrder().Should().Be(1);
            ordinary = Melee.Build(wings, game.Alice);
        }

        (restored.Id, restored.Timestamp, restored.ReplayTriggerSlot).Should().Be((id, stamp, slot));
        ordinary.Id.Should().Be(next, "the identity is taken by the one ability, and the next is made as ever");
        ordinary.ReplayTriggerSlot.Should().Be(slotsBefore + 1, "the restored one took no slot");
    }
}
