using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of the turn-change row (CR 611.2): every player has creatures of several colours and kinds, an artifact and a
/// land, with an attack and blocks on for the words that name them. What the words name changes by exactly what they print,
/// once for each spell that resolves and may choose it, and a permanent that enters afterwards does not (CR 611.2c). A
/// creature left with toughness 0 or less is gone (CR 704.5f). Read from the words and the printed cards alone.
/// </summary>
internal sealed partial class TurnChangeSpellGame : BoardSpellGame
{
    // Name, printed power and toughness, and the words that describe it.
    private static readonly (string Name, int? Power, int? Toughness, string[] Is)[] Kinds =
    [
        ("Memnite", 1, 1, ["creature", "artifact", "colorless", "permanent"]),
        ("Savannah Lions", 2, 1, ["creature", "white", "permanent"]),
        ("Walking Corpse", 2, 2, ["creature", "black", "permanent"]),
        ("Hill Giant", 3, 3, ["creature", "red", "permanent"]),
        ("Gigantosaurus", 10, 10, ["creature", "green", "permanent"]),
        ("Watchwolf", 3, 3, ["creature", "green", "white", "multicolored", "permanent"]),
        ("Sol Ring", null, null, ["artifact", "permanent"]),
        ("Fugitive Wizard", 1, 1, ["creature", "blue", "Wizard", "permanent"]),
        ("Forest", null, null, ["land", "permanent"]),
    ];

    private static readonly string[] Watched =
    [
        "Deathtouch", "Double strike", "Fear", "First strike", "Flanking", "Flying", "Haste", "Hexproof",
        "Horsemanship", "Indestructible", "Intimidate", "Lifelink", "Menace", "Reach", "Shadow", "Shroud",
        "Skulk", "Trample", "Vigilance",
    ];

    [GeneratedRegex(@"^(?:until end of turn, )?(?<who>.+?) (?:gets? (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and gains? (?<kw>.+?))?|gains? (?<kw>.+?))(?: until end of turn)?$")]
    private static partial Regex Change();

    internal override string Row => "turn-change";
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "up to two target creatures each get +2/+2 and gain flying until end of turn";
    internal override IEnumerable<string> OtherWords =>
    [
        "another target creature gets +2/+2 until end of turn",
        "up to four target permanents you control gain indestructible until end of turn",
        "creatures your opponents control get -1/-1 until end of turn",
        "target creature has base power and toughness 1/1 until end of turn",
    ];

    private sealed record Subject(string Label, Permanent Card, Player Holder, int? Power, int? Toughness, string[] Is);

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        if (CountedBoostWords.Of(words) is { } counted) return CountedBoostSpellBoard.Arrange(game, casters, foe, counted);
        // CR 107.3a: "-X/-X" shrinks by the X these games announce.
        var read = Change().Match(TurnChangeWords.Unquote(words).Replace("-X/-X", $"-{X}/-{X}", StringComparison.Ordinal));
        if (!read.Success) throw new InvalidOperationException($"The turn-change games do not know \"{words}\".");
        var who = read.Groups["who"].Value.Replace(" each", "", StringComparison.Ordinal);
        const string withCounter = " with a +1/+1 counter on it";
        var countered = who.EndsWith(withCounter, StringComparison.Ordinal);
        if (countered) who = who[..^withCounter.Length];
        const string withEquipment = "equipped ";
        var equipped = who.StartsWith(withEquipment, StringComparison.Ordinal);
        if (equipped) who = who[withEquipment.Length..];
        var mine = who.EndsWith(" you control", StringComparison.Ordinal);
        if (mine) who = who[..^" you control".Length];
        var theirs = who.EndsWith(" you don't control", StringComparison.Ordinal);
        if (theirs) who = who[..^" you don't control".Length];
        var targeted = who.Contains("target ", StringComparison.Ordinal);
        var count = who.StartsWith("up to four ", StringComparison.Ordinal) ? 4
            : who.StartsWith("two ", StringComparison.Ordinal) || who.StartsWith("up to two ", StringComparison.Ordinal)
                || who.StartsWith("one or two ", StringComparison.Ordinal) ? 2 : 1;
        // "all white creatures" and "target attacking creatures" are what is left once the choosing words are gone.
        var nouns = who.Split(' ').Where(word => word is not ("all" or "each" or "target" or "up" or "to" or "four" or "two" or "one" or "or"))
            .Select(word => word.EndsWith("less", StringComparison.Ordinal) ? word : word.TrimEnd('s')).ToArray();

        var subjects = new List<Subject>();
        foreach (var player in game.Players.OrderByDescending(p => ReferenceEquals(p, foe)))
            foreach (var kind in Kinds)
            {
                var card = (Permanent)Put(game, player, kind.Name);
                var (basePower, baseToughness) = (kind.Power, kind.Toughness);
                if (kind.Name == "Hill Giant")
                {
                    if (countered)
                    {
                        card.Counters.Add(CounterType.PlusOnePlusOne);
                        basePower++;
                        baseToughness++;
                    }
                    if (equipped)
                    {
                        ((Permanent)Put(game, player, "Shuko")).AttachTo(card);
                        basePower++; // Shuko gives +1/+0.
                    }
                }
                subjects.Add(new($"{player.Name} {kind.Name}", card, player, basePower, baseToughness, kind.Is));
            }

        var attackers = new List<Subject>();
        var blockers = new List<Subject>();
        if (nouns.Contains("attacking") || nouns.Contains("blocking"))
        {
            Subject On(Player player, string name) => subjects.Single(s => s.Holder == player && s.Card.Name == name);
            // "Blocking creature you control" blocks another player's attack.
            var (attacking, defending) = mine && nouns.Contains("blocking") ? (foe, casters[0]) : (casters[0], foe);
            attackers = [On(attacking, "Hill Giant"), On(attacking, "Savannah Lions")];
            blockers = [On(defending, "Hill Giant"), On(defending, "Walking Corpse")];
            using var scope = game.Game.EnterScope();
            LiveAttack.Declare(attacking, defending, [.. attackers.Select(a => a.Card)]);
            LiveAttack.Block(blockers[0].Card, attackers[0].Card);
            LiveAttack.Block(blockers[1].Card, attackers[1].Card);
        }

        bool Named(Subject subject) => (!(countered || equipped) || subject.Card.Name == "Hill Giant") && nouns.All(noun => noun switch
        {
            "attacking" => attackers.Contains(subject),
            "blocking" => blockers.Contains(subject),
            _ when noun.StartsWith("non", StringComparison.Ordinal) => !subject.Is.Contains(noun[3..]),
            _ => subject.Is.Contains(noun),
        });

        var named = subjects.Where(s => Named(s) && (!mine || !targeted || s.Holder == casters[0])
            && (!theirs || s.Holder != casters[0])).ToList();
        // A permanent target includes lands and other noncreatures (CR 110.1).
        var choices = nouns.Contains("permanent") ? named.OrderBy(subject => subject.Power.HasValue) : (IEnumerable<Subject>)named;
        var chosen = targeted ? choices.Take(count).ToList() : [];
        // Each spell that resolves changes what it names, or the chosen target that is still legal for it (CR 608.2b).
        int Times(Subject subject) => casters.Count(caster => (!mine || subject.Holder == caster) && (!theirs || subject.Holder != caster)
            && (targeted ? chosen.Contains(subject) : Named(subject)));

        var power = read.Groups["p"].Success ? int.Parse(read.Groups["p"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var toughness = read.Groups["t"].Success ? int.Parse(read.Groups["t"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var list = read.Groups["kw"].Success
            ? read.Groups["kw"].Value.Split([", and ", " and ", ", "], StringSplitOptions.None) : [];
        var granted = TurnChangeWords.Named(list).Select(k => char.ToUpperInvariant(k[0]) + k[1..]).ToArray();
        var gives = TurnChangeWords.Given(words);
        if (granted.Except(Watched).Any()) throw new InvalidOperationException($"A keyword of \"{words}\" is not watched.");

        // CR 113.2c: a quoted ability is one more on each permanent for each time.
        var printed = subjects.GroupBy(s => s.Card.Name).ToDictionary(g => g.Key, g => TurnChangeWords.Held(g.First().Card));
        string Line(string label, int? p, int? t, IEnumerable<string> keywords, int given = 0) =>
            $"{label} {(p is null ? "-" : $"{p}/{t}")} {string.Join(",", keywords)}" + (gives > 0 ? $" +{given}" : "");

        var expected = subjects.Select(s =>
        {
            var times = Times(s);
            var (p, t) = (s.Power + (times * power), s.Toughness + (times * toughness));
            return t is <= 0 ? $"{s.Label} gone" : Line(s.Label, p, t, times > 0 ? Watched.Where(granted.Contains) : [], gives * times);
        });

        string Seen(string label, Permanent card, bool creature) =>
            !game.Players.Any(p => p.Zones.Battlefield.GetCards().Contains(card)) || creature && card.GetEffectiveToughness() <= 0
                ? $"{label} gone"
                : Line(label, creature ? card.GetEffectivePower() : null, creature ? card.GetEffectiveToughness() : null,
                    Watched.Where(card.HasEffectiveKeyword), TurnChangeWords.Held(card) - printed[card.Name]);

        return new(
            () => string.Join("; ", subjects.Select(s => Seen(s.Label, s.Card, s.Power is not null))),
            string.Join("; ", expected))
        {
            Chosen = [.. chosen.Select(s => (object)s.Card)],
            Named = targeted ? [.. named.Select(s => (object)s.Card)] : null,
            Then = () =>
            {
                game.CheckStateBasedActions();
                // CR 611.2c: what enters afterwards is unchanged.
                var giant = (Permanent)Put(game, casters[0], "Hill Giant");
                var ring = (Permanent)Put(game, casters[0], "Sol Ring");
                (Seen("late", giant, creature: true), Seen("late", ring, creature: false)).Should()
                    .Be((Line("late", 3, 3, []), Line("late", null, null, [])), words);
                return Task.CompletedTask;
            },
        };
    }
}
