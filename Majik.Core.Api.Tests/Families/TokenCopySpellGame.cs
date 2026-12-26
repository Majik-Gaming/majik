using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the token-copy row: the permanents the words name may be chosen and no other, and each spell that
/// resolves with a legal target gives its controller one token with that permanent's copiable values and the words'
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
        var relic = (Permanent)Put(game, foe, "Darksteel Relic");
        var all = new[]
        {
            mine, legend, theirs, relic, (Permanent)Put(game, me, "Forest"), (Permanent)Put(game, foe, "Glorious Anthem"),
        };

        var phrase = words[(words.IndexOf("copy of ", StringComparison.Ordinal) + "copy of ".Length)..];
        if (phrase.IndexOf(", except", StringComparison.Ordinal) is var except and >= 0) phrase = phrase[..except];
        var yours = phrase.EndsWith(You, StringComparison.Ordinal);
        bool Named(Permanent p) => (!yours || ReferenceEquals(p.Controller, me)) && phrase switch
        {
            "target creature" or "target creature you control" => Is(p, "Creature"),
            "target artifact" => Is(p, "Artifact"),
            "target artifact or creature" => Is(p, "Artifact") || Is(p, "Creature"),
            "target artifact, creature, or land" => Is(p, "Artifact") || Is(p, "Creature") || Is(p, "Land"),
            "target permanent" or "target permanent you control" => true,
            _ => throw new InvalidOperationException($"No board names \"{phrase}\"."),
        };
        var named = all.Where(Named).Cast<Card>().ToArray();
        var keeps = !words.Contains("isn't legendary", StringComparison.Ordinal);
        // The legend where the legend rule tells the readings apart, another player's permanent where the words allow it.
        var chosen = yours ? (keeps ? mine : legend) : all.First(p => ReferenceEquals(p.Controller, foe) && Named(p));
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
            Chosen = [chosen], Named = named,
        };
    }
}
