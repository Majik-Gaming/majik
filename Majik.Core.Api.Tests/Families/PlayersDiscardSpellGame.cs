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
        string Counts(Func<Player, long> count) => string.Join(" ", game.Players.Select(count));
        return new(() => Counts(seat => events.Count(item => item.Player == seat)),
            Counts(seat => Math.Min(seat.Zones.Hand.Count,
                casters.Count(caster => (reading.Who != "target opponent" || caster != foe)
                    && reading.Names(seat, caster, foe)) * (long)reading.Count)))
        {
            Chosen = reading.Targets ? [foe] : [],
            Named = !reading.Targets ? null
                : [.. game.Players.Where(seat => reading.Who != "target opponent" || seat != casters[0])],
        };
    }
}
