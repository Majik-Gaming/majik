using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class MonarchConditionGame : TriggerConditionGame
{
    internal override string Id => "monarch";

    internal override IReadOnlyList<string> Texts => ["you're the monarch"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var king = met ? you : game.Players.First(seat => seat != you);
        if (ReferenceEquals(game.Game.Monarch, king) || !met && game.Game.Monarch is null) return;
        using (game.Game.EnterScope()) Assert.True(game.Game.BecomeMonarch(king));
    }
}
