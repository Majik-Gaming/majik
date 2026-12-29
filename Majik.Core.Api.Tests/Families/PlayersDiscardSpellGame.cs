using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PlayersDiscardSpellGame : BoardSpellGame
{
    internal override string Row => "players-discard";
    internal override string Words => "target player discards two cards";
    internal override IEnumerable<string> OtherWords =>
        ["target player discards three cards", "target opponent discards a card", "target player discards a card if able"];
    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var reading = DiscardInstructionGame.Read(words)!;
        DiscardInstructionGame.FillHands(game);
        var events = game.Record<DiscardedEvent>();
        var questions = DiscardInstructionGame.ObserveQuestions(game);
        return new(() => string.Join(" ", game.Players.Select(seat =>
                (events.Count(item => item.Player == seat), questions(seat)))), string.Join(" ", game.Players.Select(seat =>
            {
                var hand = seat.Zones.Hand.Count;
                var firings = casters.Count(caster => (reading.Who != "target opponent" || caster != foe)
                    && reading.Names(seat, caster, foe));
                var discarded = Math.Min(hand, firings * (long)reading.Count);
                var prompts = reading.AtRandom ? 0
                    : Enumerable.Range(1, firings).Count(firing => firing * (long)reading.Count < hand) * reading.Count;
                return (discarded, prompts);
            })))
        {
            Chosen = reading.Targets ? [foe] : [],
            Named = !reading.Targets ? null
                : [.. game.Players.Where(seat => reading.Who != "target opponent" || seat != casters[0])],
        };
    }
}
