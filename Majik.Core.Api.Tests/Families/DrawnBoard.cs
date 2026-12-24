using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The board of a spell that only makes players draw: each seat's hand and library before, and after the cards the
/// words say it draws.</summary>
internal static class DrawnBoard
{
    private static readonly string[] Numbers = ["", "a", "two", "three", "four", "five", "six", "seven"];

    /// <summary>The number the words end with: "… draws two cards".</summary>
    internal static int Printed(string words) => Array.IndexOf(Numbers, words.Split(' ')[^2]);

    internal static BoardSpellGame.Board Of(TestGame game, Func<Player, int> drawn)
    {
        string Now(Player p, int more) => $"{p.Zones.Hand.GetCards().Count() + more}/{p.Zones.Library.GetCards().Count() - more}";
        var expected = string.Join(" ", game.Players.Select(p => Now(p, drawn(p))));
        return new(() => string.Join(" ", game.Players.Select(p => Now(p, 0))), expected);
    }
}
