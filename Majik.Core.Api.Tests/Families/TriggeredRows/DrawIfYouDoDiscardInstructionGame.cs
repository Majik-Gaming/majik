using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may draw a card. If you do, discard a card" (CR 118.12, 603.5): the draw and the discard are the
/// controller's, and declining does neither.</summary>
internal sealed class DrawIfYouDoDiscardInstructionGame : TriggerInstructionGame
{
    internal override string Id => "draw-if-you-do-discard";

    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override IReadOnlyList<string> Words =>
    [
        "you may draw a card. If you do, discard a card",
        "you may draw two cards. If you do, discard a card",
    ];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head) : null;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var drawn = words.Contains("two cards", StringComparison.Ordinal) ? 2 : 1;
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        return times =>
        {
            Assert.Equal(times * drawn, draws.Count(e => e.Player == you));
            Assert.Equal(times, discards.Count(e => e.Player == you));
            Assert.All(discards, e => Assert.Same(you, e.Player));
        };
    }
}
