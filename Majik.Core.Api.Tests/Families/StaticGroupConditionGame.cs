using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Change the source facts separately from the recipient fixtures (CR 109.5, 611.3a).</summary>
internal static class StaticGroupConditionGame
{
    internal static bool Holds(TestGame game, Permanent source, ObjectFilter filter)
    {
        var view = LegacyBoard.CaptureForCombat(game.Game).Compute();
        var scope = new EffectScope(view, source.Ref, source.Controller!.Ref);
        return view.Board.Find(source.Ref) is { } row && filter.Matches(scope, row, view[source.Ref]);
    }

    internal static Action Satisfy(TestGame game, Permanent source, ObjectFilter filter) =>
        ConditionArrangement.Satisfy(game, source.Controller!, source, filter);
}
