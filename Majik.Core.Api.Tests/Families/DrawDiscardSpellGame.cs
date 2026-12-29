using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the draw-discard row: the controller or target draws, then discards from the resulting hand
/// (CR 121.2, 608.2c, 701.9a); nobody else's hand or library changes.</summary>
internal sealed class DrawDiscardSpellGame : BoardSpellGame
{
    private static readonly string[] Numbers = ["", "a", "two", "three", "four", "five", "six", "seven"];

    internal override string Row => "draw-discard";
    internal override string Words => "draw two cards, then discard a card";
    internal override IEnumerable<string> OtherWords =>
        ["discard a card, then draw two cards", "draw two cards, then discard a card at random", "draw two cards",
            "target player draws two card, then discards four cards", "target player draws two cards, then discard four cards",
            "target player draws two cards, then discards four cards if able", "target player draws X cards, then discards a card",
            "each player draws three cards, then discards three cards at random"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var targeted = words.StartsWith("target player draws ", StringComparison.Ordinal);
        var everyone = words.StartsWith("each player draws ", StringComparison.Ordinal);
        var wordsBySpace = words.Split(' ');
        var drawWord = wordsBySpace[targeted || everyone ? 3 : 1];
        var drawn = drawWord == "X" ? X : Array.IndexOf(Numbers, drawWord);
        var discarded = Array.IndexOf(Numbers, wordsBySpace[words.EndsWith(" at random", StringComparison.Ordinal) ? ^4 : ^2]);
        IReadOnlyList<Player> drawers = everyone ? [.. casters.SelectMany(_ => game.Players)]
            : targeted ? [.. casters.Select(_ => foe)] : casters;
        var held = targeted ? discarded : 1;
        foreach (var drawer in drawers)
            for (var i = 0; i < held; i++) game.Place(drawer, "Grizzly Bears", ZoneType.Hand);

        string Seen(Func<Player, (int Hand, int Library)> of) => string.Join(" ", game.Players.Select(p => of(p).ToString()));
        (int, int) Now(Player p) => (p.Zones.Hand.Count, p.Zones.Library.Count);
        var before = game.Players.ToDictionary(p => p, Now);
        return new(() => Seen(Now), Seen(p =>
        {
            var times = drawers.Count(drawer => drawer == p);
            return (before[p].Item1 + times * (drawn - discarded), before[p].Item2 - times * drawn);
        }))
        {
            Chosen = targeted ? [foe] : [],
            Named = targeted ? [.. game.Players] : null,
        };
    }
}
