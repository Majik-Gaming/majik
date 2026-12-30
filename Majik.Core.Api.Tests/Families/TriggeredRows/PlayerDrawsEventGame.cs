using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever [you, an opponent, a player] draws a card" and the second card each turn (CR 121.1, 121.2, 603.2):
/// real draws, the words' near misses among them. "A player" is made by the last opponent's draws, so "that player" is
/// that opponent; its own controller's draw is <c>PlayerDrawTriggerRulesTests</c>.</summary>
internal class PlayerDrawsEventGame : TriggerEventGame
{
    internal override string Id => "player-draws";

    internal override bool NamesPlayer(string head) => !head.StartsWith("Whenever you draw ", StringComparison.Ordinal);

    internal static string? DrawAgain(string head, bool drawsForOtherPlayers = false) =>
        head.Contains(" draw", StringComparison.Ordinal) && !head.Contains("second card", StringComparison.Ordinal)
        && (drawsForOtherPlayers || !head.Contains("an opponent draws ", StringComparison.Ordinal))
            ? "CR 104.4b, 121.2, 603.2, 704.5b: these draws can repeat until a library runs out."
            : null;

    internal override IReadOnlyList<string> Heads =>
    [
        "Whenever you draw a card",
        "Whenever an opponent draws a card",
        "Whenever a player draws a card",
        "Whenever you draw your second card each turn",
        "Whenever an opponent draws their second card each turn",
        // Draws outside a draw step: each counts. The draw step's first is DrawStepTriggersInAGameTests.
        "Whenever you draw a card except the first one you draw in each of your draw steps",
        "Whenever an opponent draws a card except the first one they draw in each of their draw steps",
        "Whenever a player draws a card except the first one they draw in each of their draw steps",
    ];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        var yours = head.Contains("you draw", StringComparison.Ordinal);
        var nth = head.Contains("second", StringComparison.Ordinal);
        var (actor, other) = yours ? (you, foe) : (foe, you);
        game.SetTurn(you, StepStateType.PreCombatMain);
        // Three draws of the actor, the second of which alone is "the second card", one at a time and together; the other
        // player's draws are a near miss of every head but "a player", which only the actor makes here.
        Draw(game, actor, 1);
        Draw(game, actor, 2);
        if (!head.Contains("a player", StringComparison.Ordinal)) Draw(game, other, nth ? 1 : 2);

        var happened = watch();
        await game.ResolveAsync();
        happened(nth ? 1 : 3);
    }

    protected static void Draw(TestGame game, Player player, int count)
    {
        using var scope = game.Game.EnterScope();
        Assert.Equal(count, Fx.DrawCardsForTests(player, count).Count);
    }
}
