using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Core.Targeting;

/// <summary>CR 601.2c, 602.2b, 603.3d: the quantity bounds fixed for this declaration.
/// For an exact X slot the same bound also sets the minimum. Only the integers travel with
/// the announced slots, through a fork or a copy (CR 707.10).</summary>
internal sealed record TargetCeilings(ImmutableArray<int?> Maxima)
{
    internal int? At(int slot) => Maxima[slot];

    internal static TargetCeilings? Bind(IReadOnlyList<TargetRequest?> requests, GameContext game, TargetChooser who)
    {
        if (!requests.Any(static request => request is { CountIsX: true, HasBoundCeiling: false } or { MaximumQuantity: not null })) return null;
        EffectContext? context = null;
        var bound = new int?[requests.Count];
        for (var slot = 0; slot < requests.Count; slot++)
        {
            if (requests[slot] is { CountIsX: true, HasBoundCeiling: false })
                bound[slot] = Math.Max(0, who.X ?? 0);
            else if (requests[slot]?.MaximumQuantity is { } maximum)
                bound[slot] = Math.Max(0, maximum is QuantityDef.InView { CountsNamedGraveyardCards: true, CanReadForPlayer: true }
                    && who.SourceIsSpell && who.Source is Card spell ? maximum.ForCast(who.Controller, spell)
                    : maximum.Evaluate(context ??= Context()));
        }
        return new TargetCeilings([.. bound]);

        EffectContext Context()
        {
            var source = who.Source as ICard;
            return new EffectContext(new ResolutionContext(who.Controller, null, game, [])
            {
                Source = source as Permanent,
                SourceCard = source,
                SourceObject = who.SourceObject,
                ChosenX = who.X,
                TriggeringPlayer = who.ThatPlayer,
                TriggeringAmount = who.EventAmount,
            }, source);
        }
    }

    internal IReadOnlyList<TargetRequest?> Apply(IReadOnlyList<TargetRequest?> requests)
    {
        var bound = requests.ToArray();
        for (var slot = 0; slot < bound.Length; slot++)
        {
            if (bound[slot] is not { } request || Maxima[slot] is not { } max) continue;
            if (request is { CountIsX: true, HasBoundCeiling: false }) bound[slot] = request.BindExact(max);
            else if (request.MaximumQuantity is not null) bound[slot] = request.BindMaximum(max);
        }
        return bound;
    }
}
