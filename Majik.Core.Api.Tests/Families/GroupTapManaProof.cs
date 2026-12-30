using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Abilities;
using Majik.Core.Services;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="GroupTapManaFamily"/>. Each player holds permanents of many types and subtypes: exactly the
/// caster's that the printed words name gain one tap ability making the printed mana, and nobody else's. The expectation
/// is worked from the words and the probes' own characteristics, not from the engine's filter.
/// </summary>
public sealed class GroupTapManaProof : WholeLineProof<GroupTapManaFamily>
{
    private const string Fixture = "Group Mana Fixture";

    /// <summary>The probe permanents and what is printed on each.</summary>
    internal static readonly (string Name, string Characteristics)[] Probes =
    [
        ("Spore Crawler", "creature Fungus"),
        ("Saproling", "creature Saproling"),
        ("Grizzly Bears", "creature Bear"),
        ("Llanowar Elves", "creature Elf Druid"),
        ("Sakura-Tribe Elder", "creature Snake Shaman"),
        ("Elvish Visionary", "creature Elf Shaman"),
        ("Food", "artifact Food"),
        ("Forest", "land Forest"),
    ];

    /// <summary>Whether a permanent with these characteristics is one of the words' permanents: "A and B" is either,
    /// and the noun is singular under "each".</summary>
    internal static bool Names(string words, string characteristics)
    {
        var terms = words.Replace("Each ", "", StringComparison.Ordinal).Replace(" you control", "", StringComparison.Ordinal)
            .Split(" and ").Select(term => term switch
            {
                "Creatures" => "creature",
                "Elves" => "Elf",
                "Shamans" => "Shaman",
                "Foods" => "Food",
                "Shamans" => "Shaman",
                _ => term,
            });
        return terms.Any(characteristics.Split(' ').Contains);
    }

    public static (string Symbol, string Words) Split(string parameters) =>
        parameters.Split(';') is [var symbol, var words] ? (symbol, words) : throw new FormatException(parameters);

    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = "Artifact" };

    public override void Arrange(LineReading node, Scene scene)
    {
        var game = scene.Game;
        scene.Facts["output"] = Split(node.Parameters).Symbol;
        scene.Facts["mine"] = Place(game, scene.You);
        scene.Facts["theirs"] = Place(game, game.Bob == scene.You ? game.Alice : game.Bob);
    }

    internal static Permanent[] Place(TestGame game, Player player) => Probes.Select(probe => probe.Name switch
    {
        "Saproling" => BrightcapBadgerInAGameTests.Saproling(game, player),
        "Food" => TokenFactory.CreateFood(player, game.Services.Zones),
        _ => (Permanent)game.Place(player, probe.Name),
    }).ToArray();

    internal static int[] Count(TestGame game, IReadOnlyList<Permanent> probes, string symbol) => probes
        .Select(probe => Payment.AbilitiesOf(probe, game.Services.Effects).Count(a => a.ManaGenerated == ManaCost.Parse(symbol)))
        .ToArray();

    private static readonly string[] Symbols = ["{W}", "{U}", "{B}", "{R}", "{G}", "{C}"];

    // Counted for every symbol: the check asks for the printed one, whatever the played reading makes.
    private static Dictionary<string, (int[] Mine, int[] Theirs)> Counts(
        TestGame game, Permanent[] mine, Permanent[] theirs, string output) =>
        Symbols.Append(output).Distinct(StringComparer.Ordinal)
            .ToDictionary(symbol => symbol, symbol => (Count(game, mine, symbol), Count(game, theirs, symbol)));

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var mine = (Permanent[])scene.Facts["mine"]!;
        var theirs = (Permanent[])scene.Facts["theirs"]!;
        var output = (string)scene.Facts["output"]!;
        var before = Counts(scene.Game, mine, theirs, output);
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        scene.Facts["gained"] = Counts(scene.Game, mine, theirs, output).ToDictionary(pair => pair.Key, pair => (
            pair.Value.Mine.Zip(before[pair.Key].Mine, (after, was) => after - was).ToArray(),
            pair.Value.Theirs.Zip(before[pair.Key].Theirs, (after, was) => after - was).ToArray()));
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var (symbol, words) = Split(node.Parameters);
        var (mine, theirs) = ((Dictionary<string, (int[], int[])>)scene.Facts["gained"]!)[symbol];
        mine.Should().Equal(Probes.Select(probe => Names(words, probe.Characteristics) ? 1 : 0),
            $"only {words} gain the ability");
        theirs.Should().OnlyContain(gained => gained == 0, "nobody else's permanents gain it");
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (output, words) = Split(node.Parameters);
        string[] changes =
        [
            "{G};Creatures you control", "{G};Elves you control", "{G};Each Fungus and Saproling you control",
            "{B};Each Fungus and Saproling you control", "{B};Elves you control", "{W};Creatures you control",
            "{G};Foods you control",
        ];
        foreach (var parameters in changes)
            if (parameters != node.Parameters) yield return node with { Parameters = parameters };
        if (output.Length > "{G}".Length)
        {
            var fewer = output[..^3] + ";" + words;
            if (!changes.Contains(fewer)) yield return node with { Parameters = fewer };
        }
    }
}
