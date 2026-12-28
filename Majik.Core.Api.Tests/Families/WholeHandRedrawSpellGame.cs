using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WholeHandRedrawSpellGame : BoardSpellGame
{
    internal const string Partition = "whole-hand-redraw";
    internal override string Row => Partition;
    internal override string Words => "discard your hand, then draw two cards";

    internal override IEnumerable<string> OtherWords =>
        ["discard your hand, then draw", "discard your hand, then draw zero cards", "discard your hand, draw two cards"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        foreach (var player in casters.Distinct())
        {
            game.Place(player, "Mountain", ZoneType.Hand);
            for (var i = 0; i < 24; i++) game.Place(player, "Forest", ZoneType.Library);
            foreach (var caster in casters.Where(caster => caster == player)) game.Script(caster).QueueYesNo(true);
        }

        // The published spell's draw amount is fixed. The dependent wording can reuse this fixture too.
        var draw = CardText.Families.SpellInstructionRows.CardCount.Read(
            words.AsSpan(words.LastIndexOf("draw ", StringComparison.Ordinal) + "draw ".Length), extended: true) ?? 1;
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var totalDiscards = casters.Distinct().Count() + (casters.Count - casters.Distinct().Count()) * draw;
        return new Board(() => $"{drawn.Count}:{discarded.Count}", $"{casters.Count * draw}:{totalDiscards}");
    }
}
