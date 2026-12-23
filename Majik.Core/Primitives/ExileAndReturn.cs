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
        var zones = ResolvingGame.Zones(ctx, null)
            ?? throw new InvalidOperationException("Exiling and returning requires a resolving game.");

        // What each permanent is as it leaves, and the card it stands for afterwards (CR 708.9, 712.8a).
        var leaving = new (ObjectRef Ref, Card Card, bool Token)[permanents.Count];
        var moves = new ZoneMove[permanents.Count];
        for (var i = 0; i < permanents.Count; i++)
        {
            var permanent = (Permanent)permanents[i];
            leaving[i] = (permanent.Ref, ZoneService.StandsFor(permanent) ?? permanent, permanent.IsToken);
            moves[i] = new ZoneMove(permanent, ZoneType.Exile);
        }

        var committed = await zones.MoveCardsReportingAsync(moves, ctx).ConfigureAwait(false);

        // CR 111.7, 614.6. A token never returns, and a card sent elsewhere is not the exiled card.
        var exiled = new List<Card>(permanents.Count);
        foreach (var (was, card, token) in leaving)
        {
            if (token || card.Zone != ZoneType.Exile) continue;
            foreach (var move in committed)
            {
                if (move.Original != was || move.To != ZoneType.Exile) continue;
                exiled.Add(card);
                break;
            }
        }
        if (exiled.Count == 0) return;

        var you = context.Controller;
        if (effect.When == ReturnTime.Now)
        {
            await Return(exiled, effect.Under, you, effect.Tapped, effect.With, ctx).ConfigureAwait(false);
            return;
        }

        var triggers = ResolvingGame.Triggers(ctx, null)
            ?? throw new InvalidOperationException("Creating a delayed return requires a resolving game.");
        // CR 603.7a-c. One ability for all of them, about the cards as they are in exile.
        var program = new TriggerProgram.NextEndStepReturnProgram(LogicalClockScope.Current.NextTimestamp(),
            "Return the exiled cards to the battlefield", effect.Under, effect.Tapped, effect.With);
        var operands = DelayedObjectOperands.Capture(ctx, context.SourceCard ?? exiled[0], About.Objects(exiled));
        triggers.RegisterDelayed(program.Build(operands, you, identity: null));
    }

    // CR 603.7c. Only a card still the exiled object and still in exile returns.
    internal static ValueTask ReturnTracked(About about, ResolutionContext ctx, ReturnedUnder under, bool tapped,
        (CounterType Type, int Amount)? with)
    {
        var cards = new List<Card>();
        foreach (var card in about.StillThere)
            if (card is Card { Zone: ZoneType.Exile } exiled) cards.Add(exiled);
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
