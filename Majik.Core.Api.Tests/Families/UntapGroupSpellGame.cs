using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the untap-group row: every player has a tapped creature, artifact and land, and the ones the words
/// name are untapped, another player's only where the words do not say "you control" (CR 109.5, 701.26b).</summary>
internal sealed class UntapGroupSpellGame : BoardSpellGame
{
    internal override string Row => "untap-group";
    internal override string Words => "untap all creatures you control";
    internal override IEnumerable<string> OtherWords =>
        ["untap all creatures", "untap all creatures that attacked this turn", "tap all creatures you control"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var all = game.Players.SelectMany(player => new[] { "Grizzly Bears", "Sol Ring", "Forest" }
            .Select(name => (Permanent)Put(game, player, name))).ToList();
        foreach (var permanent in all) permanent.Tap();
        bool Named(Permanent p)
        {
            var mine = casters.Contains(p.Controller!);
            return words switch
            {
                "untap all creatures you control" => mine && p.Name == "Grizzly Bears",
                "untap all nonland permanents you control" => mine && p.Name != "Forest",
                "untap all lands you control" => mine && p.Name == "Forest",
                "untap all artifacts" => p.Name == "Sol Ring",
                _ => throw new InvalidOperationException($"No board for \"{words}\"."),
            };
        }

        string State(Func<Permanent, bool> tapped) => string.Join(" ", all.Select(p => $"{p.Name}:{tapped(p)}"));
        var expected = State(p => !Named(p));
        return new(() => State(p => p.IsTapped), expected);
    }
}
