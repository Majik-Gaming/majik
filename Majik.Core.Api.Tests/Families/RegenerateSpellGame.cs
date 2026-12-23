using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the regenerate row: after the spell, each permanent is destroyed by a spell of its opponent. What was
/// given a shield stays, tapped, and the rest goes (CR 614.8, 701.19a).</summary>
internal sealed class RegenerateSpellGame : BoardSpellGame
{
    internal override string Row => "regenerate";
    internal override string Words => "regenerate target creature";
    internal override IEnumerable<string> OtherWords =>
        ["regenerate all creatures", "regenerate target land", "regenerate this creature"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var me = casters[0];
        var creature = Put(game, me, "Grizzly Bears");
        var other = Put(game, me, "Hill Giant");
        var artifact = Put(game, me, "Howling Mine");
        var theirs = Put(game, foe, "Elite Vanguard");
        var each = words == "regenerate each creature you control";
        var chosen = words.EndsWith("permanent", StringComparison.Ordinal) ? artifact : creature;
        Card[] all = [creature, other, artifact, theirs];
        // A copy is its controller's spell, so "you" of it is the copier.
        Card[] shielded = each ? [.. all.Where(c => Is(c, "Creature") && casters.Contains(c.Controller!))] : [chosen];
        string Seen(Func<Card, string> of) => string.Join(" ", all.Select(c => $"{c.Name}:{of(c)}"));
        return new(
            () => Seen(c => c is Permanent { Zone: Majik.Core.Zones.ZoneType.Battlefield } p ? (p.IsTapped ? "tapped" : "there") : "gone"),
            Seen(c => shielded.Contains(c) ? "tapped" : "gone"))
        {
            Chosen = each ? [] : [chosen],
            Named = each ? null : [.. all.Where(c => words.EndsWith("permanent", StringComparison.Ordinal) || Is(c, "Creature"))],
            Then = async () =>
            {
                game.SetTurn(foe);
                foreach (var card in all)
                {
                    var (destroy, mana) = Is(card, "Creature") ? ("Murder", "BBB") : ("Shatter", "RR");
                    await ScenarioKit.Cast(game, foe, destroy, mana, card);
                    await game.ResolveAsync();
                }
            },
        };
    }
}
