using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 702.88a. A resolving hand cast creates one delayed ability as its card is exiled by rebound.</summary>
[CastsWhileResolving]
internal static class Rebound
{
    internal const string Keyword = "Rebound";

    // Definitions, grants and factories supply typed markers. Printed metadata alone is a label.
    internal static bool Has(ICard card) => KeywordMarkers.HasFactoryMarker(card, Keyword);

    // CR 702.88a, 702.27a. Only a resolving spell that can rebound carries these choices.
    internal sealed record Move : ZoneMoveIntent
    {
        internal Move(ZoneMoveIntent original, Player caster, bool buybackCompetes) : base(original)
        {
            Caster = caster;
            BuybackCompetes = buybackCompetes;
        }

        internal Player Caster { get; }
        internal bool BuybackCompetes { get; }
        internal bool Rebounded { get; init; }
    }

    internal static readonly IReplacementEffect<ZoneMoveIntent> ExileOnResolution = new LambdaReplacement<ZoneMoveIntent>(
        static (move, _) => move is Move { FromZone: ZoneType.Stack, ToZone: ZoneType.Graveyard },
        static (move, _) => (Move)move with { ToZone = ZoneType.Exile, Rebounded = true }, tag: Keyword);

    internal static readonly IReplacementEffect<ZoneMoveIntent> ReturnForBuyback = new LambdaReplacement<ZoneMoveIntent>(
        static (move, _) => move is Move { BuybackCompetes: true, FromZone: ZoneType.Stack, ToZone: ZoneType.Graveyard },
        static (move, _) => move with { ToZone = ZoneType.Hand }, tag: "Buyback");

    internal static void Register(Player caster, Card card, ObjectRef source, int? transforms, ObjectRef exiled)
    {
        if (!caster.IsInGame || caster.Game?.Services.Triggers is not { } triggers) return;
        var program = new TriggerProgram.ReboundProgram(LogicalClockScope.Current.NextTimestamp(),
            $"Rebound: cast {card.Name} without paying its mana cost");
        // CR 400.7, 603.7c, 603.7f. The source was the spell. The instruction names the
        // new object committed by that move, even if a notification already moved the card again.
        var operands = new DelayedObjectOperands(card, About.Objects(new TriggeringObject(card, exiled)),
            (source, transforms), ExpiresAtCleanup: false);
        triggers.RegisterDelayed(program.Build(operands, caster, identity: null));
    }

    internal static async ValueTask Resolve(About about, ResolutionContext ctx)
    {
        if (about.StillThere.SingleOrDefault() is not { Zone: ZoneType.Exile } card) return;
        // CR 702.88b. A cast for an alternative cost: additional costs and taxes are still paid.
        await new ResolvingCastOffer(ctx.Controller, EffectCast.WithoutPaying())
            .FromExileAsync(ctx, card, card.Ref, Keyword).ConfigureAwait(false);
    }
}
