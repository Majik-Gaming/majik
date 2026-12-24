using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the token-copy row: the creatures the words name may be chosen and no other, and each spell that
/// resolves with a legal target gives its controller one token with that creature's copiable values and the words'
/// exceptions (CR 111.2, 115.1a, 608.2b, 707.2, 707.9).</summary>
internal sealed class TokenCopySpellGame : BoardSpellGame
{
    private const string You = "you control";

    internal override string Row => "token-copy";
    internal override string Words => "create a token that's a copy of target creature";
    internal override IEnumerable<string> OtherWords =>
    [
        "create a token that's a copy of target creature card in your graveyard",
        "create a token that's a copy of target player", "create two tokens that are copies of target creature",
        "create a token that's a copy of target creature, except it's 1/1",
        "create a token that's a copy of target creature. it gains haste",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var me = casters[0];
        var mine = (Permanent)Put(game, me, "Grizzly Bears");
        var legend = (Permanent)Put(game, me, "Isamaru, Hound of Konda");
        var theirs = (Permanent)Put(game, foe, "Hill Giant");
        Put(game, me, "Forest");
        Put(game, foe, "Glorious Anthem");

        var yours = words.Contains(You, StringComparison.Ordinal);
        var keeps = !words.Contains("isn't legendary", StringComparison.Ordinal);
        // The legend where the legend rule tells the readings apart, another player's creature where the words allow it.
        var chosen = !yours ? theirs : keeps ? mine : legend;
        var named = yours ? new Card[] { mine, legend } : [mine, legend, theirs];
        // CR 707.10c, 608.2b: a copy keeps the target, which is illegal for another player where the words say "you control".
        var makers = casters.Where(c => !yours || ReferenceEquals(c, me)).ToArray();
        var flying = words.Contains("flying", StringComparison.Ordinal);

        string Seen(Player player) => string.Join(",", player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => p.IsToken)
            .Select(p => $"{p.Name}/{ReferenceEquals(p.Controller, player)}/{p.HasEffectiveKeyword("Flying")}"));
        string Token(Player maker) => casters.Contains(maker) && makers.Contains(maker)
            ? $"{chosen.Name}/True/{flying || chosen.HasEffectiveKeyword("Flying")}" : "";

        return new(
            () => string.Join(";", casters.Select(Seen)) + $" {chosen.Zone}",
            string.Join(";", casters.Select(Token)) + $" {ZoneType.Battlefield}")
        {
            Chosen = [chosen], Named = [.. named],
        };
    }
}
