using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The game of one reading of <see cref="LandSearchActivationFamily"/>: the cost is paid as the ability is activated
/// (CR 602.2b); the search, the move, the shuffle and the untap sentence happen as it resolves, in printed order
/// (CR 701.23, 701.24a, 608.2c). Every expectation comes from the reading's own words, never from the engine's filter.
/// A search for several takes a card offered each time. A hand destination reveals exactly the chosen cards publicly.
/// Its readings are played from a fixture card; only the named-card games in
/// <see cref="LandSearchActivationProofTests"/> supply record claims.
/// </summary>
public sealed class LandSearchActivationProof : WholeLineProof<LandSearchActivationFamily>
{
    private const string Fixture = "Search Fixture";

    // Beside what a reading finds: basic lands, a basic with no basic land type, a snow basic, nonbasic lands with basic
    // land types (CR 305.6), a nonbasic with none and a card that is no land.
    internal static readonly string[] Lands =
    [
        "Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Snow-Covered Island",
        "Temple Garden", "Watery Grave", "Dryad Arbor", "Darksteel Citadel", "Snow-Covered Forest",
    ];

    public override string PartitionOf(LineReading node) => LandSearchActivationFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = Kind(node) };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Fixture] = node;

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var original = (LineReading)scene.Facts[Fixture]!;
        var builder = Kind(original) switch
        {
            "Land" => CardDefinition.Land(Fixture),
            "Artifact" => CardDefinition.Artifact(Fixture, "{0}"),
            "Enchantment" => CardDefinition.Enchantment(Fixture, "{0}"),
            _ => CardDefinition.Creature(Fixture, "{0}", 1, 1),
        };
        if (!omitLine) builder.WithAbility(Family.Define(node)!.Value.Single());
        var definition = builder.Build();
        return Play(scene.Game, scene.You, () =>
        {
            var source = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition, scene.You));
            source.ClearSummoningSickness();
            return source;
        }, original, Family.TryRender(original)!);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        ScenarioKit.Unchanged(before, after, 1);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        LineReading With(string partition, string costs, string quality, string word, string? lands) => node with
        {
            Parameters = lands is null ? $"{partition};{costs};{quality};{word}" : $"{partition};{costs};{quality};{word};{lands}",
        };
        var untap = parts[0] == LandSearchActivationFamily.Untap ? parts[^1] : null;
        // What stands after the quality: the word, and for several lands their number and whether they share a type.
        var (partition, costs, quality) = (parts[0], parts[1], parts[2]);
        var word = string.Join(';', parts[3..(untap is null ? parts.Length : 4)]);

        foreach (var other in new[]
                 {
                     LandSearchActivationFamily.Battlefield, LandSearchActivationFamily.Tapped,
                     LandSearchActivationFamily.Hand, LandSearchActivationFamily.Untap,
                 })
            if (other != partition)
                yield return With(other, costs, quality, word, other == LandSearchActivationFamily.Untap ? "4" : null);

        var paid = costs.Split('+');
        var mana = paid.FirstOrDefault(IsMana);
        yield return With(partition, mana is null ? $"{{1}}+{costs}" : costs.Replace(mana, "{3}{3}", StringComparison.Ordinal), quality, word, untap);
        if (mana is not null && paid.Length > 1)
            yield return With(partition, string.Join('+', paid.Where(c => c != mana)), quality, word, untap);
        yield return With(partition,
            paid.Contains("{T}") ? string.Join('+', paid.Where(c => c != "{T}")) : $"{costs}+{{T}}", quality, word, untap);
        if (paid.Length > 1)
            yield return With(partition, string.Join('+', paid.Take(paid.Length - 1)), quality, word, untap);

        yield return With(partition, costs,
            quality.StartsWith("basic ", StringComparison.Ordinal) ? quality["basic ".Length..] : $"basic {quality}", word, untap);
        yield return With(partition, costs, quality == "land" ? "Forest" : "land", word, untap);
        foreach (var words in OtherWords(parts[..(untap is null ? parts.Length : 4)], 3))
            yield return With(partition, costs, quality, words, untap);
        if (untap is not null)
        {
            var lands = int.Parse(untap, System.Globalization.CultureInfo.InvariantCulture);
            yield return With(partition, costs, quality, word, $"{lands - 1}");
            yield return With(partition, costs, quality, word, $"{lands + 1}");
        }
    }

    /// <summary>The other ways to say what was looked for: from <paramref name="parts"/>[<paramref name="word"/>] on,
    /// "it" or "that card", or "them" or "those cards" with a number and perhaps "shared".</summary>
    internal static IEnumerable<string> OtherWords(string[] parts, int word)
    {
        var (count, shared) = HowMany(parts, word);
        if (count == 1)
        {
            yield return parts[word] == "it" ? "that card" : "it";
            yield return "them;up to 2";
            yield break;
        }

        var (called, number) = (parts[word], parts[word + 1]);
        var tail = shared ? ";shared" : "";
        yield return "it";
        yield return $"{(called == "them" ? "those cards" : "them")};{number}{tail}";
        yield return $"{called};{(number.StartsWith(UpTo, StringComparison.Ordinal) ? number[UpTo.Length..] : UpTo + number)}{tail}";
        yield return $"{called};{number.Replace($"{count}", $"{(count == 2 ? 3 : count - 1)}", StringComparison.Ordinal)}{tail}";
        yield return $"{called};{number}{(shared ? "" : ";shared")}";
    }

    private const string UpTo = "up to ";

    /// <summary>How many cards a citation's words look for, and whether they share a land type.</summary>
    internal static (int Count, bool Shared) HowMany(string[] parts, int word)
    {
        if (parts[word] is "it" or "that card") return (1, false);
        var number = parts[word + 1];
        return (int.Parse(number.StartsWith(UpTo, StringComparison.Ordinal) ? number[UpTo.Length..] : number,
                System.Globalization.CultureInfo.InvariantCulture),
            parts.Length > word + 2 && parts[word + 2] == "shared");
    }

    private static readonly Dictionary<string, string[]> Types = new(StringComparer.Ordinal)
    {
        ["Forest"] = ["Forest"], ["Island"] = ["Island"], ["Swamp"] = ["Swamp"], ["Mountain"] = ["Mountain"],
        ["Plains"] = ["Plains"], ["Snow-Covered Island"] = ["Island"], ["Snow-Covered Forest"] = ["Forest"],
        ["Temple Garden"] = ["Forest", "Plains"], ["Watery Grave"] = ["Island", "Swamp"], ["Dryad Arbor"] = ["Forest"],
    };

    /// <summary>Takes a card offered, up to <paramref name="count"/> times, into <paramref name="picked"/>: the first that
    /// is not a shock land, whose own question as it enters is not this proof's (CR 614.12).</summary>
    internal static void TakeTheFirst(TestGame game, Player player, int count, List<ICard> picked)
    {
        for (var i = 0; i < count; i++)
            game.Script(player).QueueLibraryPick(offered =>
            {
                var first = offered.FirstOrDefault(card => card.Name is not ("Temple Garden" or "Watery Grave"))
                    ?? offered.FirstOrDefault();
                if (first is not null) picked.Add(first);
                return first;
            });
    }

    /// <summary>One question for each card until the number is found or none is left to take (CR 701.23b), each offering
    /// what the words allow from <paramref name="library"/>: after the first of cards that share a land type, only those
    /// that share one with it (CR 205.3i).</summary>
    internal static void Offered(string quality, int count, bool shared, IReadOnlyList<string> library,
        IReadOnlyList<IReadOnlyList<ICard>> asked, IReadOnlyList<ICard> picked)
    {
        var expected = library.Where(Findable(quality).Contains).ToList();
        var questions = 0;
        do
        {
            asked.Count.Should().BeGreaterThan(questions);
            asked[questions].Select(c => c.Name).Should().BeEquivalentTo(expected);
            picked.Count.Should().BeGreaterThan(questions);
            var taken = picked[questions].Name;
            expected.Remove(taken);
            if (shared && questions == 0)
                expected = [.. expected.Where(name => Types.GetValueOrDefault(name, [])
                    .Intersect(Types.GetValueOrDefault(taken, [])).Any())];
            questions++;
        }
        while (questions < count && expected.Count > 0);

        asked.Should().HaveCount(questions);
        picked.Should().HaveCount(questions).And.OnlyHaveUniqueItems();
    }

    /// <summary>The names, of <see cref="Lands"/> and the stock library, a card with these words can find.</summary>
    internal static IReadOnlySet<string> Findable(string quality)
    {
        var basic = quality.StartsWith("basic ", StringComparison.Ordinal);
        var named = basic ? quality["basic ".Length..] : quality;
        string[] basics =
            ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Snow-Covered Island", "Snow-Covered Forest"];
        return Lands.Where(name => !basic || basics.Contains(name))
            .Where(name => named == "land" || named.Split('|').Any(t => Types.GetValueOrDefault(name, []).Contains(t)))
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static ActivatedAbility Search(Permanent source, string? line = null) =>
        source.Abilities.OfType<ActivatedAbility>().Where(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.SearchForLands })
            .Where(ability => line is null || ability.Label == line)
            .Should().ContainSingle().Which;

    /// <summary>
    /// Plays the activation of <paramref name="source"/> and judges it by <paramref name="reading"/>. An untap line is
    /// played twice from two sources: one land short of its number the found land stays tapped, then at the number it
    /// untaps.
    /// </summary>
    internal static async Task Play(TestGame game, Player you, Func<Permanent> source, LineReading reading, string line,
        bool leave = false)
    {
        var parts = reading.Parameters.Split(';');
        var (partition, quality) = (parts[0], parts[2]);
        var costs = parts[1].Split('+');
        var untapAt = partition == LandSearchActivationFamily.Untap
            ? int.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture)
            : 0;
        var (count, shared) = HowMany(parts, 3);

        foreach (var name in Lands) game.Place(you, name, ZoneType.Library);
        // Fillers: two short of an untap line's number, otherwise enough that an untap sentence would show.
        for (var i = 0; i < (untapAt > 0 ? untapAt - 2 : 4); i++) game.Place(you, "Mountain");
        var shuffled = game.Record<LibraryShuffledEvent>();
        var revealed = game.Record<CardRevealedEvent>();

        for (var turn = 1; turn <= (untapAt > 0 ? 2 : 1); turn++)
        {
            var permanent = source();
            var ability = Search(permanent, line);
            ability.Label.Should().Be(line);
            if (costs.Contains("Discard a card")) game.Place(you, "Memnite", ZoneType.Hand);
            if (costs.Any(c => c is "Sacrifice a land" or "Sacrifice a Forest or Plains")) game.Place(you, "Plains");
            var otherCreature = costs.Contains("Sacrifice another creature") ? game.Place(you, "Grizzly Bears") : null;
            var mana = string.Concat(costs.Where(IsMana));
            if (mana.Length > 0) game.AddMana(you, mana);
            var library = you.Zones.Library.GetCards().Select(c => c.Name).ToList();
            var others = game.Players.Where(p => p != you)
                .Select(p => (Player: p, Library: p.Zones.Library.GetCards().ToArray())).ToArray();
            var lands = you.Zones.Battlefield.GetCards().Count(c => c.HasType(Majik.Core.Cards.Types.CardType.Land));
            var hand = you.Zones.Hand.GetCards().Count();
            var seen = game.Script(you).LibraryPicksSeen.Count;
            var revealsBefore = revealed.Count;
            var picked = new List<ICard>();
            TakeTheFirst(game, you, count, picked);

            (await game.ActivateAsync(you, ability)).Should().BeTrue();

            you.ManaPool.Total.Should().Be(0);
            game.Services.Stack.GetAll().Should().ContainSingle();
            var sacrificed = costs.Any(c => c.StartsWith("Sacrifice this ", StringComparison.Ordinal));
            if (sacrificed) permanent.Zone.Should().NotBe(ZoneType.Battlefield);
            else
            {
                permanent.Zone.Should().Be(ZoneType.Battlefield);
                permanent.IsTapped.Should().Be(costs.Contains("{T}"));
            }
            if (costs.Contains("Discard a card")) you.Zones.Hand.GetCards().Count().Should().Be(hand - 1);
            if (otherCreature is not null) otherCreature.Zone.Should().BeOneOf(ZoneType.Graveyard, ZoneType.Exile);
            you.Zones.Library.GetCards().Should().HaveCount(library.Count);
            shuffled.Should().HaveCount(turn - 1);

            if (leave && permanent.Zone == ZoneType.Battlefield) ScenarioKit.Leave(game, permanent, ZoneType.Exile);
            await game.ResolveAsync();

            Offered(quality, count, shared, library,
                [.. game.Script(you).LibraryPicksSeen.Skip(seen).Select(p => p.Candidates)], picked);
            shuffled.Should().HaveCount(turn).And.OnlyContain(e => e.Player == you);
            var searchReveals = revealed.Skip(revealsBefore).ToArray();
            searchReveals.Select(reveal => reveal.Card).Should().Equal(partition == LandSearchActivationFamily.Hand ? picked : []);
            searchReveals.Should().OnlyContain(reveal => reveal.Player == you && reveal.From == ZoneType.Library && reveal.Viewers == null);
            you.Zones.Library.GetCards().Should().HaveCount(library.Count - picked.Count);
            foreach (var card in picked)
            {
                if (partition == LandSearchActivationFamily.Hand)
                {
                    card.Zone.Should().Be(ZoneType.Hand);
                    continue;
                }

                var found = card.Should().BeAssignableTo<Permanent>().Which;
                found.Zone.Should().Be(ZoneType.Battlefield);
                found.Controller.Should().BeSameAs(you);
                var tapped = partition == LandSearchActivationFamily.Tapped
                    || (untapAt > 0 && you.Zones.Battlefield.GetCards().Count(c => c.HasType(Majik.Core.Cards.Types.CardType.Land)) < untapAt);
                found.IsTapped.Should().Be(tapped, $"{lands} lands were there before the search");
            }
            foreach (var other in others) other.Player.Zones.Library.GetCards().Should().Equal(other.Library);
        }
    }

    // What the fixture for a reading is: the kind its cost says it sacrifices, else a creature.
    private static string Kind(LineReading node) =>
        node.Parameters.Contains("Sacrifice this land", StringComparison.Ordinal) ? "Land"
        : node.Parameters.Contains("Sacrifice this artifact", StringComparison.Ordinal) ? "Artifact"
        : node.Parameters.Contains("Sacrifice this enchantment", StringComparison.Ordinal) ? "Enchantment"
        : "Creature";

    private static bool IsMana(string cost) => cost.StartsWith('{') && cost != "{T}";
}
