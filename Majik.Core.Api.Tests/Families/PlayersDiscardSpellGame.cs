using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Zones;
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
        var fixedWords = DiscardInstructionGame.Read(words);
        var paidPower = words.EndsWith("the sacrificed creature's power", StringComparison.Ordinal);
        var reading = fixedWords ?? new DiscardInstructionGame("target player", 1, false);
        DiscardInstructionGame.FillHands(game);
        var events = game.Record<DiscardedEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        int Questions(Player player) => log.Entries.Sum(entry => entry.Decision switch
        {
            ChooseOne<ICard> { Context.Reason: DecisionReason.FromHand } one when one.For == player => 1,
            ChooseSome<ICard> { Context.Reason: DecisionReason.FromHand } some when some.For == player => some.Min,
            _ => 0,
        });
        if (words.Contains("for each swamp", StringComparison.OrdinalIgnoreCase))
            foreach (var caster in casters.Distinct())
                for (var i = 0; i < 2; i++) game.Place(caster, "Swamp");
        if (words.Contains("for each basic land type", StringComparison.OrdinalIgnoreCase))
            foreach (var caster in casters.Distinct())
                foreach (var land in new[] { "Swamp", "Forest", "Island" }) game.Place(caster, land);
        if (words.Contains("named Mind Burst", StringComparison.OrdinalIgnoreCase))
            game.Place(foe, "Mind Burst", ZoneType.Graveyard);

        var before = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Hand.Count);
        string Expected() => string.Join(" ", game.Players.Select(seat =>
        {
            var hand = before[seat];
            var count = fixedWords?.Count ?? (paidPower ? ObjectAmountWitness.PaidPower(game)
                : words.StartsWith("converge", StringComparison.OrdinalIgnoreCase) ? 1
                : words.Contains("for each basic land type", StringComparison.OrdinalIgnoreCase) ? 3 : 2);
            var firings = casters.Count(caster => (reading.Who != "target opponent" || caster != foe)
                && reading.Names(seat, caster, foe));
            var discarded = Math.Min(hand, firings * (long)count);
            var prompts = reading.AtRandom ? 0
                : Enumerable.Range(1, firings).Count(firing => firing * (long)count < hand) * count;
            return (discarded, prompts);
        }));
        return new(() => string.Join(" ", game.Players.Select(seat =>
                (events.Count(item => item.Player == seat), Questions(seat)))), "")
        {
            ExpectedAfterPayment = Expected,
            Chosen = reading.Targets ? [foe] : [],
            Named = !reading.Targets ? null
                : [.. game.Players.Where(seat => reading.Who != "target opponent" || seat != casters[0])],
        };
    }
}
