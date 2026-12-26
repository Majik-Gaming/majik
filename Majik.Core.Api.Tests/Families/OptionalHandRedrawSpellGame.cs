using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OptionalHandRedrawSpellGame : BoardSpellGame
{
    internal const string Partition = "optional-hand-redraw";
    internal override string Row => Partition;
    internal override string Words => "each player may discard their hand and draw five cards";
    internal override IEnumerable<string> OtherWords =>
    [
        "each player discards their hand and draws five cards",
        "each opponent may discard their hand and draw five cards",
        "each player may discard their hand and draw that many cards",
        "each player may discard their hand and draw five cards, then lose 5 life",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var count = CardCount.Read(words.AsSpan(words.LastIndexOf("draw ", StringComparison.Ordinal) + "draw ".Length))!.Value;
        var accepting = game.Players.Where(p => !ReferenceEquals(p, foe)).ToArray();
        foreach (var player in game.Players)
        {
            for (var i = 0; i < count * casters.Count + 1; i++) game.Place(player, "Plains", ZoneType.Library);
            foreach (var _ in casters) game.Script(player).QueueYesNo(accepting.Contains(player));
            game.Place(player, "Island", ZoneType.Hand);
        }
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        bool PaidCost(DiscardedEvent e) => e.WasCost == words.Contains("If they do", StringComparison.Ordinal);

        return new Board(
            () => $"{drawn.Count}:{discarded.Count}:{discarded.All(PaidCost)}:{foe.Zones.Hand.Count}",
            $"{accepting.Length * casters.Count * count}:{accepting.Length * (1 + count * (casters.Count - 1))}:True:1");
    }
}
