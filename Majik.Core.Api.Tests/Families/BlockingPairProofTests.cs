using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.BlockingPairInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>One creature a pair rule is probed against, with what it is (the oracle reads these, never the engine's filter).</summary>
internal sealed record PairProbe(
    string Name, string Cost, int Power, int Toughness, string Colors = "", bool Artifact = false, bool Legendary = false,
    bool Token = false, string Subtype = "", string Keyword = "");

/// <summary>
/// CR 509.1b, as the whole-line proof of the pair rule: a creature that carries one reading is put against a field of probe
/// creatures, and for each probe the declaration judge says whether the probe may block the creature and whether the creature
/// may block the probe. The expected answer is worked out from the printed words alone (<see cref="Matches"/>), over probes
/// that differ in color, type, subtype, power, keyword and token-ness, so a reading that is widened, narrowed or turned round
/// (a blocker for an attacker, "except" for "by") is a different answer.
/// </summary>
public sealed class BlockingPairProof : WholeLineProof<BlockingPairFamily>
{
    internal const int HostPower = 4;

    internal static readonly PairProbe[] Probes =
    [
        new("Probe Bear", "{1}{G}", 2, 2, "G", Subtype: "Bear"),
        new("Probe Giant", "{3}{R}", 3, 3, "R", Subtype: "Giant"),
        new("Probe Behemoth", "{4}{G}", 5, 5, "G", Subtype: "Dinosaur"),
        new("Probe Mite", "{1}", 1, 1, Artifact: true),
        new("Probe Flyer", "{2}{U}", 2, 2, "U", Subtype: "Spirit", Keyword: "Flying"),
        new("Probe Angel", "{3}{W}{W}", 4, 4, "W", Keyword: "Flying"),
        new("Probe Wall", "{1}{R}", 0, 4, "R", Subtype: "Wall", Keyword: "Defender"),
        new("Probe Spider", "{2}{G}", 1, 3, "G", Keyword: "Reach"),
        new("Probe Human", "{W}", 1, 1, "W", Legendary: true, Subtype: "Human"),
        new("Probe Rogue", "{B}", 1, 1, "B", Subtype: "Rogue"),
        new("Probe Horror", "{1}{B}{R}", 3, 2, "BR", Subtype: "Glimmer"),
        new("Probe Guard", "{W}{U}", 2, 2, "WU", Artifact: true, Subtype: "Saproling"),
        new("Probe Token", "{1}{G}", 2, 2, "G", Token: true, Subtype: "Bear"),
    ];

    private static readonly string[] Kinds = ["by", "except", "block", "both"];

    private static readonly string[] Neighbours =
    [
        "creatures with power 2 or less", "creatures with power 3 or greater", "creatures with flying", "white creatures",
        "artifact creatures", "Walls", "creatures with flying or reach", "black and/or red creatures",
    ];

    private static readonly Dictionary<string, string> Plurals = new(StringComparer.Ordinal)
    {
        ["Walls"] = "Wall", ["Humans"] = "Human", ["Dinosaurs"] = "Dinosaur", ["Glimmers"] = "Glimmer", ["Saprolings"] = "Saproling",
        ["Spirits"] = "Spirit", ["Rogues"] = "Rogue",
    };

    private static readonly Dictionary<string, string> ColorLetters = new(StringComparer.Ordinal)
    {
        ["white"] = "W", ["blue"] = "U", ["black"] = "B", ["red"] = "R", ["green"] = "G",
    };

    private static readonly Regex PowerTest = new(@"^(?:(\w+) )?creatures with power (\d+) or (less|greater)$", RegexOptions.CultureInvariant);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self == "This creature" ? "Fixture Bird" : node.Self!,
        TypeLine = "Creature — Bird",
    };

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts["answers"] = Answers(node.Parameters, HostPower);

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var entity = Host(node);
        var def = CardDefinition.Creature(entity.Name, "{4}", HostPower, HostPower).WithKeyword("Reach");
        var host = game.Place(scene.You, (Permanent)DefinitionBuild.Build(def, scene.You));
        if (!omitLine)
            BlockingPairFamily.Give(node, entity, (Permanent)host, game.Services.Effects, 1, Family.TryRender(node)!);
        var foe = game.Players.First(p => !ReferenceEquals(p, scene.You));
        scene.Facts["observed"] = Observe(game, (Permanent)host, foe);
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        Assert.Equal((string[])scene.Facts["answers"]!, (string[])scene.Facts["observed"]!);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var original = Answers(node.Parameters, HostPower);
        return Candidates(node.Parameters)
            .Where(parameters => parameters != node.Parameters)
            .Where(parameters => !Answers(parameters, HostPower).SequenceEqual(original))
            .Select(parameters => node with { Parameters = parameters })
            .Where(mutant => Family.TryRender(mutant) is { } line && mutant.Equals(Family.Read(Host(mutant), line)));
    }

    private static IEnumerable<string> Candidates(string parameters)
    {
        if (parameters is "lower" or "higher")
        {
            yield return parameters == "lower" ? "higher" : "lower";
            yield return "by;creatures with power 2 or less";
            yield return "by;creatures with greater power";
            yield break;
        }
        var split = parameters.IndexOf(';');
        var kind = parameters[..split];
        var phrase = parameters[(split + 1)..];
        foreach (var other in Kinds) yield return $"{other};{phrase}";
        foreach (var near in Neighbours) yield return $"{kind};{near}";
        if (PowerTest.Match(phrase) is { Success: true } power)
        {
            var n = int.Parse(power.Groups[2].Value, CultureInfo.InvariantCulture);
            var prefix = power.Groups[1].Success ? power.Groups[1].Value + " " : "";
            foreach (var step in new[] { n - 1, n + 1 })
                if (step >= 0) yield return $"{kind};{prefix}creatures with power {step} or {power.Groups[3].Value}";
            var flipped = power.Groups[3].Value == "less" ? "greater" : "less";
            yield return $"{kind};{prefix}creatures with power {n} or {flipped}";
        }
    }

    /// <summary>What a probe is answered, worked out from the words of the reading alone: whether the probe may block the
    /// creature, and whether the creature may block the probe.</summary>
    internal static (bool ProbeMayBlockIt, bool ItMayBlockProbe) Expected(string parameters, int sourcePower, PairProbe probe)
    {
        switch (parameters)
        {
            case "lower": return (probe.Power >= sourcePower, true);
            case "higher": return (probe.Power <= sourcePower, true);
        }
        var split = parameters.IndexOf(';');
        var matches = Matches(parameters[(split + 1)..], probe, sourcePower);
        return parameters[..split] switch
        {
            "by" => (!matches, true),
            "except" => (matches, true),
            "block" => (true, !matches),
            "both" => (!matches, !matches),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };
    }

    internal static string[] Answers(string parameters, int sourcePower) =>
        [.. Probes.Select(probe => Line(probe, Expected(parameters, sourcePower, probe)))];

    private static string Line(PairProbe probe, (bool ProbeMayBlockIt, bool ItMayBlockProbe) answer) =>
        $"{probe.Name}: blocks it {answer.ProbeMayBlockIt}, blocked by it {answer.ItMayBlockProbe}";

    private static bool Matches(string phrase, PairProbe probe, int sourcePower)
    {
        if (phrase.Contains(" and/or ", StringComparison.Ordinal))
            return phrase.Split(" and/or ").Any(part => Matches(part, probe, sourcePower));
        if (phrase == "creatures with greater power") return probe.Power > sourcePower;
        if (PowerTest.Match(phrase) is { Success: true } power)
        {
            var n = int.Parse(power.Groups[2].Value, CultureInfo.InvariantCulture);
            var inRange = power.Groups[3].Value == "less" ? probe.Power <= n : probe.Power >= n;
            return inRange && (!power.Groups[1].Success || Matches(power.Groups[1].Value + " creatures", probe, sourcePower));
        }
        if (phrase == "artifact creatures") return probe.Artifact;
        if (phrase == "legendary creatures") return probe.Legendary;
        if (phrase == "creature tokens") return probe.Token;
        if (ColorLetters.TryGetValue(phrase, out var bare)) return probe.Colors.Contains(bare, StringComparison.Ordinal);
        if (phrase.EndsWith(" creatures", StringComparison.Ordinal) && ColorLetters.TryGetValue(phrase[..^" creatures".Length], out var color))
            return probe.Colors.Contains(color, StringComparison.Ordinal);
        if (Plurals.TryGetValue(phrase, out var subtype)) return probe.Subtype == subtype;
        const string With = "creatures with ";
        if (phrase.StartsWith(With, StringComparison.Ordinal))
            return phrase[With.Length..].Split(" or ").Any(word => string.Equals(probe.Keyword, word, StringComparison.OrdinalIgnoreCase));
        throw new ArgumentException($"No expectation is written for \"{phrase}\".");
    }

    /// <summary>The creature against the probes, each put on the other player's side: the judge's answers for both directions.</summary>
    internal static string[] Observe(TestGame game, Permanent source, Player foe)
    {
        var lines = new List<string>();
        Permanent? bear = null;
        foreach (var probe in Probes)
        {
            Permanent permanent;
            if (probe.Token)
            {
                permanent = TokenFactory.CreateCopies(bear!, foe, 1, game.Services.Zones).Single();
            }
            else
            {
                var def = CardDefinition.Creature(probe.Name, probe.Cost, probe.Power, probe.Toughness);
                if (probe.Artifact) def.WithType(CardType.Artifact);
                if (probe.Legendary) def.WithSupertype(CardSupertype.Legendary);
                if (probe.Subtype.Length > 0) def.WithSubtype(Enum.Parse<CardSubtype>(probe.Subtype));
                if (probe.Keyword.Length > 0) def.WithKeyword(probe.Keyword);
                permanent = (Permanent)game.Place(foe, (Permanent)DefinitionBuild.Build(def, foe));
                if (probe.Name == "Probe Bear") bear = permanent;
            }
            lines.Add(Line(probe, (Allowed(game, source, permanent), Allowed(game, permanent, source))));
        }
        return [.. lines];
    }
}

[Trait("Category", "Guard")]
public sealed class BlockingPairProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + BlockingPairFamily.FamilyName;
    private static readonly BlockingPairFamily Family = new();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task Baseline()
    {
        var proof = new BlockingPairProof();
        foreach (var reading in proof.PoolReadings) await ProofRunner.For(proof).Baseline(reading);
    }

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public Task PrintedCard(string name) => Plays(name, Variant.Plain);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public void LastKnownInformation() => new BlockingPairInAGameTests().ALeavingAndReturningCreatureHasItsPrintedRuleOnceAndNoThisTurnRule();

    private Task Sweep(Variant variant) =>
        new BlockingPairProof().Sweep("", variant, (card, cell) => Plays(card, cell), output,
            (card, cell) => Plays(card, cell, omitLine: true));

    private static Task Plays(string name, Variant variant, bool omitLine = false)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var card = table.Put(name);
        var reading = Assert.Single(Family.LinesOf(name)).Reading;
        var effects = game.Services.Effects;
        if (omitLine) effects.Register(AbilityEffects.LoseAll(card));
        // Isolate the pair rule from the card's other printed keywords (flying, defender, other evasion); reach lets it block
        // the probes that fly.
        foreach (var keyword in card.Abilities.OfType<KeywordAbility>().ToArray())
            effects.Register(AbilityEffects.RemoveUntilEndOfTurn(card, keyword.Keyword));
        effects.Register(AbilityEffects.Grant(card, "Reach"));
        var power = card.GetEffectivePower();
        Assert.Equal(BlockingPairProof.Answers(reading.Parameters, power), BlockingPairProof.Observe(game, card, table.Foe));
        // CR 802.4: the rule reads the creatures of whichever player is attacked or attacking, at every seat.
        foreach (var bystander in table.Bystanders)
            Assert.Equal(BlockingPairProof.Answers(reading.Parameters, power), BlockingPairProof.Observe(game, card, bystander));
        return Task.CompletedTask;
    }

    [Fact]
    public void EveryReadingRoundTrips()
    {
        var hits = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(hit => hit.Reading is not null).ToArray();
        Assert.NotEmpty(hits);
        foreach (var hit in hits)
        {
            Assert.Equal(hit.Line.Text, Family.TryRender(hit.Reading!));
            Assert.Equal(hit.Reading, Family.Uncite(Family.Cite(hit.Reading!), hit.Card));
            // Every printed phrase has an expectation written from its words: a new phrase in the pool needs one.
            Assert.Equal(BlockingPairProof.Probes.Length, BlockingPairProof.Answers(hit.Reading!.Parameters, 3).Length);
        }
        Assert.Contains(hits, hit => hit.Reading!.Parameters == "lower");
        Assert.Contains(hits, hit => hit.Reading!.Parameters == "higher");
        foreach (var kind in new[] { "by;", "except;", "block;", "both;" })
            Assert.Contains(hits, hit => hit.Reading!.Parameters.StartsWith(kind, StringComparison.Ordinal));
        Assert.DoesNotContain(hits, hit => hit.Card.Faces.Count > 0);
    }

    [Theory]
    [InlineData("This creature can't be blocked by creatures with power 2 or less. Draw a card.")]
    [InlineData("This creature can't be blocked by more than one creature.")]
    [InlineData("This creature can't be blocked by creatures you control.")]
    [InlineData("This creature can't be blocked by other creatures.")]
    [InlineData("This creature can't be blocked by creatures with toughness 2 or less.")]
    [InlineData("This creature can't be blocked by creatures with the same name as another creature.")]
    [InlineData("This creature can't block alone.")]
    [InlineData("This creature can't block this turn.")]
    [InlineData("This creature can't block creatures with power 2 or greater unless you control a Human.")]
    [InlineData("Enchanted creature can't be blocked by Walls.")]
    [InlineData("Equipped creature can't block creatures with power 2 or greater.")]
    [InlineData("Another creature can't be blocked by Walls.")]
    [InlineData("Creatures with power less than this creature's power can't block creatures you control.")]
    [InlineData("Create a token with \"This token can't be blocked by Walls.\"")]
    [InlineData("As long as you control a Human, this creature can't be blocked by Walls.")]
    public void ReaderRejectsOtherRestrictionsAndQuotedText(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature" }, text));

    [Theory]
    [InlineData("This creature can't be blocked by Walls.", "by;Walls")]
    [InlineData("This creature can't be blocked except by creatures with flying.", "except;creatures with flying")]
    [InlineData("This creature can't block creatures with power 2 or greater.", "block;creatures with power 2 or greater")]
    [InlineData("This creature can't block or be blocked by creatures with power 2 or greater.", "both;creatures with power 2 or greater")]
    [InlineData("Creatures with power less than this creature's power can't block it.", "lower")]
    [InlineData("Creatures with power greater than this creature's power can't block it.", "higher")]
    public void ReaderReadsEachShape(string text, string parameters) =>
        Assert.Equal(parameters, Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature" }, text)?.Parameters);

    [Fact]
    public void AVehicleOrAnotherCardTypeIsNotRead() =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Artifact — Vehicle" }, "This creature can't be blocked by Walls."));
}
