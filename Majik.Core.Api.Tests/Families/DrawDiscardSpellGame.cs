using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the draw-discard row: the controller of each spell draws, then discards from the hand they then hold
/// (CR 121.2, 608.2c, 701.9a); nobody else's hand or library changes.</summary>
internal sealed class DrawDiscardSpellGame : BoardSpellGame
{
    private static readonly string[] Numbers = ["", "a", "two", "three", "four"];

    internal override string Row => "draw-discard";
    internal override string Words => "draw two cards, then discard a card";
    internal override IEnumerable<string> OtherWords =>
        ["discard a card, then draw two cards", "draw two cards, then discard a card at random", "draw two cards"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var parts = words.Split(' ');
        var drawn = parts[1] == "X" ? X : Array.IndexOf(Numbers, parts[1]);
        var discarded = Array.IndexOf(Numbers, parts[^2]);
        foreach (var caster in casters) game.Place(caster, "Grizzly Bears", ZoneType.Hand);
        string Seen(Func<Player, (int Hand, int Library)> of) => string.Join(" ", game.Players.Select(p => of(p).ToString()));
        (int, int) Now(Player p) => (p.Zones.Hand.GetCards().Count(), p.Zones.Library.GetCards().Count());
        var before = game.Players.ToDictionary(p => p, Now);
        return new(() => Seen(Now), Seen(p => casters.Contains(p)
            ? (before[p].Item1 + drawn - discarded, before[p].Item2 - drawn) : before[p]));
    }
}
