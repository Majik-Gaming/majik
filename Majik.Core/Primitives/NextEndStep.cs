using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

internal static class NextEndStep
{
    private static class BottomDraw
    {
        internal static readonly TriggeredAbilityDef Frame =
            new(new TriggerDef.Reflexive("draw a card"), new EffectDef.Draw(QuantityDef.Of(1)));
    }

    // CR 603.7c, 603.7e, 800.4a: keep the entrant and source incarnations and the resolving controller.
    internal static void ForEntrant(ResolutionContext ctx, ICard source, TriggeringObject entrant, EntrantAtNextEndStep instruction)
    {
        var controller = ctx.Controller;
        if (!controller.IsInGame) return;
        var triggers = ResolvingGame.Triggers(ctx, null)
            ?? throw new InvalidOperationException("Creating a delayed hand entry rider requires a resolving game.");
        Register(ctx, source, controller, About.Objects(entrant),
            instruction.Program(LogicalClockScope.Current.NextTimestamp()), triggers);
    }

    // CR 603.7d, 702.109a, 702.152a, 702.185a: what the spell does to the permanent it became, at the next end step.
    // The delayed ability is controlled by the player who controlled the spell as it resolved.
    internal static void ForPaidPermanent(ResolutionContext ctx, Permanent entrant, Player controller, PaidAtNextEndStep what)
    {
        if (!controller.IsInGame) return;
        var triggers = ResolvingGame.Triggers(ctx, null)
            ?? throw new InvalidOperationException("Creating a delayed ability for a paid price requires a resolving game.");
        var created = LogicalClockScope.Current.NextTimestamp();
        var name = entrant.Name;
        TriggerProgram.NextEndStepProgram program = what switch
        {
            PaidAtNextEndStep.ReturnsToHand => new TriggerProgram.NextEndStepToHandProgram(created,
                $"Return {name} to its owner's hand at the beginning of the next end step"),
            PaidAtNextEndStep.IsSacrificed => new TriggerProgram.NextEndStepSacrificeProgram(created,
                $"Sacrifice {name} at the beginning of the next end step"),
            PaidAtNextEndStep.IsExiledForLater => new TriggerProgram.NextEndStepWarpProgram(created,
                $"Exile {name} at the beginning of the next end step"),
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        };
        var operands = DelayedObjectOperands.Capture(ctx, entrant, About.Objects(entrant));
        triggers.RegisterDelayed(program.Build(operands, controller, identity: null));
    }

    // CR 400.7, 603.7c, 702.109a: the same permanent, whoever controls it, goes to its owner's hand.
    internal static async ValueTask ReturnTrackedToHand(About about, ResolutionContext ctx)
    {
        if (about.StillThere.SingleOrDefault() is not { IsPresentOnBattlefield: true } card) return;
        var zones = ResolvingGame.Zones(ctx, null)
            ?? throw new InvalidOperationException("Resolving a delayed return requires a resolving game.");
        await zones.MoveCardAsync(card, ZoneType.Battlefield, ZoneType.Hand, ctx).ConfigureAwait(false);
    }

    // CR 702.185a: exile it. Its owner may cast the card once this turn has ended, for as long as it stays there.
    internal static async ValueTask ExileWarped(About about, ResolutionContext ctx)
    {
        if (about.StillThere.SingleOrDefault() is not Card { IsPresentOnBattlefield: true, Owner: { } owner } card) return;
        var zones = ResolvingGame.Zones(ctx, null)
            ?? throw new InvalidOperationException("Resolving a delayed exile requires a resolving game.");
        await zones.MoveCardAsync(card, ZoneType.Battlefield, ZoneType.Exile, ctx).ConfigureAwait(false);
        if (card is Permanent { IsToken: true } || card.Zone != ZoneType.Exile || owner.Game is not { } game) return;
        card.GrantRuntimeExileCastAfter(owner, game.TurnNumber);
    }

    // CR 603.7c–e, 800.4d: one delayed ability holds this batch and the resolving ability's controller.
    internal static void Sacrifice(ResolutionContext ctx, ICard source, Player controller, About about, TriggerManager triggers)
    {
        if (!controller.IsInGame || about.Named.Count == 0) return;
        Register(ctx, source, controller, about,
            new TriggerProgram.NextEndStepSacrificeProgram(LogicalClockScope.Current.NextTimestamp(),
                $"Sacrifice {(about.Named.Count == 1 ? "it" : "them")} at the beginning of the next end step"), triggers);
    }

    private static void Register(ResolutionContext ctx, ICard source, Player controller, About about,
        TriggerProgram.NextEndStepProgram program, TriggerManager triggers) =>
        triggers.RegisterDelayed(program.Build(DelayedObjectOperands.Capture(ctx, source, about), controller, identity: null));

    // CR 400.7, 603.7c, 701.21a, 702.26b: Fx checks control and sacrifices the still-present objects together.
    internal static async ValueTask SacrificeTracked(About about, ResolutionContext ctx)
    {
        var present = about.StillThere.Where(static card => card.IsPresentOnBattlefield).ToArray();
        if (present.Length > 0)
            await Fx.SacrificeAsync(present, ctx).ConfigureAwait(false);
    }

    // CR 400.3, 400.7, 603.7c, 702.26b: a change of control leaves the operand intact.
    // CR 603.12, 614.6: the reflexive ability is created only for the committed library move.
    internal static async ValueTask BottomTrackedThenDraw(About about, ResolutionContext ctx)
    {
        if (about.StillThere.SingleOrDefault() is not { IsPresentOnBattlefield: true, Owner: { } owner } card
            || ctx.SourceCard is not { } source) return;
        var zones = ResolvingGame.Zones(ctx, null)
            ?? throw new InvalidOperationException("Resolving a delayed library move requires a resolving game.");
        var expected = card.Ref;
        var moves = await zones.MoveCardsReportingAsync(
            [new ZoneMove(card, ZoneType.Library, owner) { ExpectedObject = expected }], ctx).ConfigureAwait(false);
        if (ctx.Controller.IsInGame && moves is [{ From: ZoneType.Battlefield, To: ZoneType.Library, Original: var original }]
            && original == expected)
            await ReflexiveTrigger.FireAsync(BottomDraw.Frame, source, ctx.Controller, ctx).ConfigureAwait(false);
    }

    /// <summary>
    /// CR 513.1–2, 603.7b–c: return the exact battlefield object at the next end step that begins.
    /// It may be on a later turn if this end step has begun or is skipped.
    /// </summary>
    internal static void ReturnToCommand(ResolutionContext ctx, ICard source, TriggeringObject permanent)
    {
        var triggers = ResolvingGame.Triggers(ctx, null)
            ?? throw new InvalidOperationException("Creating a delayed return requires a resolving game.");
        var program = new TriggerProgram.NextEndStepCommandReturnProgram(LogicalClockScope.Current.NextTimestamp(),
            "Return the permanent to its owner's command zone");
        var operands = DelayedObjectOperands.Capture(ctx, source, About.Objects(permanent));
        triggers.RegisterDelayed(program.Build(operands, ctx.Controller, identity: null));
    }

    // CR 400.7, 603.7c. The move uses the owner's zone and the ordinary replacement pipeline.
    internal static async ValueTask ReturnTrackedToCommand(About about, ResolutionContext ctx)
    {
        if (about.StillThere.SingleOrDefault() is not { IsPresentOnBattlefield: true } card) return;
        var zones = ResolvingGame.Zones(ctx, null)
            ?? throw new InvalidOperationException("Resolving a delayed return requires a resolving game.");
        await zones.MoveCardAsync(card, ZoneType.Battlefield, ZoneType.Command, ctx).ConfigureAwait(false);
    }
}
