using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the tap row: the creatures the words name may be chosen, as many as they allow, and each chosen one
/// becomes tapped and no other (CR 115.1a, 701.26a).</summary>
internal sealed class TapSpellGame : BoardSpellGame
{
    internal override string Row => "tap";
    internal override string Words => "tap up to two target creatures";
    internal override IEnumerable<string> OtherWords =>
        ["tap all creatures", "untap up to two target creatures", "tap target creature and put a stun counter on it"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var all = new List<Card>
        {
            Put(game, foe, "Hill Giant"), Put(game, foe, "Grizzly Bears"), Put(game, casters[0], "Memnite"),
            Put(game, foe, "Storm Crow"), Put(game, foe, "Forest"),
        };
        var most = words.Contains("three", StringComparison.Ordinal) ? 3 : words.Contains("two", StringComparison.Ordinal) ? 2 : 1;
        var named = all.Where(c => Is(c, "Creature")
            && !(words.EndsWith("without flying", StringComparison.Ordinal) && c.Name == "Storm Crow")).ToList();
        var chosen = named.Take(most).ToList();
        string Tapped(Func<Card, bool> tapped) => string.Join(" ", all.Select(c => $"{c.Name}:{tapped(c)}"));
        return new(() => Tapped(c => ((Permanent)c).IsTapped), Tapped(chosen.Contains))
        {
            Chosen = [.. chosen], Named = [.. named],
        };
    }
}
