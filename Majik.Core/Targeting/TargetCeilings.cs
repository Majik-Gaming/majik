using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Core.Targeting;

/// <summary>CR 601.2c, 602.2b, 603.3d: the quantity bounds fixed for this declaration.
/// Only the integers travel with the announced slots, through a fork or a copy (CR 707.10).</summary>
internal sealed record TargetCeilings(ImmutableArray<int?> Maxima)
{
    internal int? At(int slot) => Maxima[slot];

    internal static TargetCeilings? Bind(IReadOnlyList<TargetRequest?> requests, GameContext game, TargetChooser who)
    {
        if (!requests.Any(request => request?.MaximumQuantity is not null)) return null;
        var source = who.Source as ICard;
        var context = new EffectContext(new ResolutionContext(who.Controller, null, game, [])
        {
            Source = source as Permanent,
            SourceCard = source,
            SourceObject = who.SourceObject,
            ChosenX = who.X,
            TriggeringPlayer = who.ThatPlayer,
        }, source);
        var bound = new int?[requests.Count];
        for (var slot = 0; slot < requests.Count; slot++)
            if (requests[slot]?.MaximumQuantity is { } maximum)
                bound[slot] = Math.Max(0, maximum.Evaluate(context));
        return new TargetCeilings([.. bound]);
    }

    internal IReadOnlyList<TargetRequest?> Apply(IReadOnlyList<TargetRequest?> requests)
    {
        var bound = requests.ToArray();
        for (var slot = 0; slot < bound.Length; slot++)
            if (bound[slot] is { MaximumQuantity: not null } request && Maxima[slot] is { } max)
                bound[slot] = request.BindMaximum(max);
        return bound;
    }
}
