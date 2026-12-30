using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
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
        if (filter.ReadsOnlyPlayerFacts)
            return LiveDefinition.Matches(filter, new LiveScope(source, source.Controller, game.Services.Effects), source);
        var view = LegacyBoard.CaptureForCombat(game.Game).Compute();
        var scope = new EffectScope(view, source.Ref, source.Controller!.Ref);
        return view.Board.Find(source.Ref) is { } row && filter.Matches(scope, row, view[source.Ref]);
    }

    internal static async Task Verify(TestGame game, Permanent source, ObjectFilter filter, Action<string> check)
    {
        var playerFact = StaticPlayerConditionGame.Handles(filter);
        if (playerFact) await StaticPlayerConditionGame.PrepareFalse(game, source.Controller!, filter);
        // The arrangement says what is so, not the engine: a condition read the wrong way round fails here.
        else if (StaticSourceConditionGame.PrepareFalse(game, source, filter)) Holds(game, source, filter).Should().BeFalse();
        check("the group checks the source's starting state");
        if (Holds(game, source, filter)) return;
        var undo = await Satisfy(game, source, filter);
        Holds(game, source, filter).Should().BeTrue();
        check("the source meets the printed condition");
        // The blessing cannot be lost by its player (CR 702.131b). A separate control-change game exercises the loss.
        if (filter is ObjectFilter.YouHoldTheBlessing) return;
        await undo();
        if (playerFact) Holds(game, source, filter).Should().BeFalse();
        check("the source returns to its previous state");
    }

    internal static async Task<Func<Task>> Satisfy(TestGame game, Permanent source, ObjectFilter filter)
    {
        if (StaticPlayerConditionGame.Handles(filter))
            return await StaticPlayerConditionGame.Enable(game, source.Controller!, source, filter);
        var undo = ConditionArrangement.Satisfy(game, source.Controller!, source, filter);
        return () =>
        {
            undo();
            return Task.CompletedTask;
        };
    }
}
