using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapGroupSpellGame : BoardSpellGame
{
    internal const string Partition = "tap-group";
    internal override string Row => Partition;
    internal override string Words => "tap all creatures your opponents control";
    internal override IEnumerable<string> OtherWords => ["tap target creature", "tap all creatures from exile"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        ArrangeGroup(game, casters, foe, words);

    internal static Board ArrangeGroup(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var permanents = TapGroupBoard.Place(game);
        var expected = permanents.Select(p => casters.Any(caster => TapGroupBoard.Picks(words, p, null, caster, foe)));
        return new(() => string.Join(" ", permanents.Select(p => p.IsTapped)), string.Join(" ", expected))
        {
            Chosen = TapGroupBoard.Aims(words) ? [foe] : [],
            Named = TapGroupBoard.Aims(words) ? [.. game.Players.Where(p => !TapGroupBoard.OpponentOnly(words) || p != casters[0])] : null,
        };
    }
}

/// <summary>Independent board expectations for the tap instructions in the pool.</summary>
internal static class TapGroupBoard
{
    internal static Permanent[] Place(TestGame game, bool includeLegend = true) =>
        [.. game.Players.SelectMany(player => new[]
        {
            "Grizzly Bears", "Silvercoat Lion", "Wind Drake", "Hill Giant", "Cloud Spirit",
            "Isamaru, Hound of Konda", "Forest", "Island", "Sol Ring",
        }.Where(name => includeLegend || name != "Isamaru, Hound of Konda")
            .Select(name => (Permanent)game.Place(player, name)))];

    internal static bool OpponentOnly(string words) => words.Contains(" target opponent controls", StringComparison.Ordinal);
    internal static bool Aims(string words) => OpponentOnly(words) || words.Contains(" target player controls", StringComparison.Ordinal);

    internal static bool Picks(string words, Permanent permanent, Permanent? source, Player controller, Player target)
    {
        var group = words["tap ".Length..];
        if (Aims(words))
        {
            group = group.Replace(" target opponent controls", " you control", StringComparison.Ordinal)
                .Replace(" target player controls", " you control", StringComparison.Ordinal);
            controller = target;
        }

        foreach (var (word, color) in new[] { ("nonwhite ", ManaColor.White), ("nonblue ", ManaColor.Blue) })
        {
            if (!group.Contains(word, StringComparison.Ordinal)) continue;
            if (permanent.GetEffectiveColors().Contains(color)) return false;
            group = group.Replace(word, "", StringComparison.Ordinal);
        }

        return TriggeredLineGames.Picks(group, permanent, source, controller, []);
    }
}
