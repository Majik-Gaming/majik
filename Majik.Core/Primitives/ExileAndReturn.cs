using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

/// <summary>Exile some permanents and return the cards, now or at the next end step: one exile of all of them, then one
/// entry of those that are in exile.</summary>
internal static class ExileAndReturn
{
    internal static async Task Run(EffectDef.ExileThenReturn effect, IReadOnlyList<ICard> permanents, EffectContext context)
    {
        var ctx = context.Resolution;
        var exiled = await ExileAsync(permanents, ctx).ConfigureAwait(false);
        if (exiled.Count == 0) return;

        var you = context.Controller;
        if (effect.When == ReturnTime.Now)
        {
            await Return(exiled, effect.Under, you, effect.Tapped, effect.With, ctx).ConfigureAwait(false);
            return;
        }

        var program = new TriggerProgram.NextEndStepReturnProgram(LogicalClockScope.Current.NextTimestamp(),
            "Return the exiled cards to the battlefield", effect.Under, effect.Tapped, effect.With);
        ScheduleReturn(program, About.Objects(exiled), context.SourceCard ?? exiled[0], ctx);
    }

    /// <summary>Exile <paramref name="permanents"/> as one event and give the cards that are then in exile: a token is
    /// none (CR 111.7), and neither is a card a replacement sent elsewhere (CR 614.6). A melded or face-down permanent
    /// is its card (CR 708.9, 712.6a).</summary>
    internal static async Task<List<Card>> ExileAsync(IReadOnlyList<ICard> permanents, ResolutionContext ctx)
    {
        var zones = ResolvingGame.Zones(ctx, null)
            ?? throw new InvalidOperationException("Exiling for a later instruction requires a resolving game.");

        // What each permanent is as it leaves, and the card it stands for afterwards.
        var leaving = new (ObjectRef Ref, Card Card, bool Token)[permanents.Count];
        var moves = new ZoneMove[permanents.Count];
        for (var i = 0; i < permanents.Count; i++)
        {
            var permanent = (Permanent)permanents[i];
            leaving[i] = (permanent.Ref, ZoneService.StandsFor(permanent) ?? permanent, permanent.IsToken);
            moves[i] = new ZoneMove(permanent, ZoneType.Exile);
        }

        var committed = await zones.MoveCardsReportingAsync(moves, ctx).ConfigureAwait(false);

        // Keep input order for linked effects without searching the committed batch once per permanent.
        if (leaving.Length == 1)
        {
            var (was, card, token) = leaving[0];
            var single = new List<Card>(1);
            if (!token && card.Zone == ZoneType.Exile)
                foreach (var move in committed)
                {
                    if (move.Original != was || move.To != ZoneType.Exile) continue;
                    single.Add(card);
                    break;
                }
            return single;
        }
        var reachedExile = new HashSet<ObjectRef>();
        foreach (var move in committed)
            if (move.To == ZoneType.Exile) reachedExile.Add(move.Original);
        var exiled = new List<Card>(reachedExile.Count);
        foreach (var (was, card, token) in leaving)
            if (!token && card.Zone == ZoneType.Exile && reachedExile.Contains(was)) exiled.Add(card);
        return exiled;
    }

    // CR 603.7a-c. One ability about the objects as they were when the instruction found them.
    internal static void ScheduleReturn(TriggerProgram.NextEndStepProgram program, About about, ICard source, ResolutionContext ctx)
    {
        var triggers = ResolvingGame.Triggers(ctx, null)
            ?? throw new InvalidOperationException("Creating a delayed return requires a resolving game.");
        triggers.RegisterDelayed(program.Build(DelayedObjectOperands.Capture(ctx, source, about), ctx.Controller, identity: null));
    }

    // CR 603.7c. Only the same object in the expected zone returns.
    internal static ValueTask ReturnTracked(About about, ResolutionContext ctx, ZoneType expected, ReturnedUnder under, bool tapped,
        (CounterType Type, int Amount)? with)
    {
        var cards = new List<Card>();
        foreach (var card in about.StillThere)
            if (card.Zone == expected) cards.Add(card);
        // CR 603.7d, 603.7e: "your" is the delayed ability's controller.
        return cards.Count == 0 ? ValueTask.CompletedTask : Return(cards, under, ctx.Controller, tapped, with, ctx);
    }

    // CR 110.2a, 603.6a. One entry of all of them; an Aura's host and every "as it enters" choice are asked as they enter.
    private static ValueTask Return(IReadOnlyList<Card> cards, ReturnedUnder under, Player? you, bool tapped,
        (CounterType Type, int Amount)? with, ResolutionContext ctx)
    {
        var entries = new List<ZoneMove>(cards.Count);
        foreach (var card in cards)
            if ((under == ReturnedUnder.You ? you : card.Owner) is { } controller)
                entries.Add(new ZoneMove(card, ZoneType.Battlefield, controller, tapped)
                {
                    EntersWith = with,
                    ExpectedObject = card.Ref,
                });
        return ZoneService.PutOntoBattlefieldAsync(entries, ctx, ResolvingGame.Zones(ctx, null));
    }
}
