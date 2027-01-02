using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the untap row (CR 115.1a, 701.26b).</summary>
internal sealed class UntapSpellGame : BoardSpellGame
{
    internal override string Row => "untap";
    internal override string Words => "untap target permanent";
    internal override IEnumerable<string> OtherWords => ["untap all creatures", "tap target permanent", "untap it"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        TapSpellBoard.Of(game, casters, foe, words);
}

/// <summary>A board of two creatures, a land and another player's creature, for the words of a tap or untap spell.</summary>
internal static class TapSpellBoard
{
    internal static BoardSpellGame.Board Of(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var read = TapWordsRead.Of(words);
        List<Permanent> all =
        [
            Put(game, foe, "Hill Giant"), Put(game, foe, "Grizzly Bears"), Put(game, casters[0], "Memnite"),
            Put(game, foe, "Storm Crow"), Put(game, foe, "Forest"),
        ];
        // Words that take several lands need them.
        if (read.Nouns.Contains("land")) all.AddRange([Put(game, casters[0], "Island"), Put(game, foe, "Mountain")]);
        if (read.CountIsX && read.Nouns.Any(noun => noun is "artifact" or "noncreature artifact"))
            all.AddRange(Enumerable.Range(0, read.Count).Select(_ => Put(game, foe, "Darksteel Relic")));
        if (read.Untaps)
            foreach (var permanent in all) permanent.Tap();
        var named = all.Where(c => read.Nouns.Any(noun => noun == "permanent" || IsA(c, noun))
            && (read.Side switch
            {
                "you control" => c.Controller == casters[0],
                "an opponent controls" or "your opponents control" or "you don't control" => c.Controller != casters[0],
                "without flying" => c.Name != "Storm Crow",
                _ => true,
            })).ToList();
        var chosen = named.Take(read.Count).ToList();
        string State(Func<Permanent, bool> tapped) => string.Join(" ", all.Select(c => $"{c.Name}:{tapped(c)}"));
        return new(() => State(c => c.IsTapped), State(c => chosen.Contains(c) ? !read.Untaps : read.Untaps))
        {
            Chosen = [.. chosen.Cast<object>()], Named = [.. named.Cast<object>()],
        };
    }

    private static bool IsA(Permanent permanent, string noun)
    {
        var types = Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(permanent.Name)!.TypeLine;
        return noun switch
        {
            "nonland permanent" => !types.Contains("Land", StringComparison.Ordinal),
            "noncreature artifact" => types.Contains("Artifact", StringComparison.Ordinal) && !types.Contains("Creature", StringComparison.Ordinal),
            _ => types.Contains(noun, StringComparison.OrdinalIgnoreCase),
        };
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name, Majik.Core.Zones.ZoneType.Battlefield);
        card.ClearSummoningSickness();
        return card;
    }
}
