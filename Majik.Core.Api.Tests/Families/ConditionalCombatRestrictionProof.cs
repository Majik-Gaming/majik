using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using static Majik.Core.Api.Tests.Families.ConditionalCombatRestrictionInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A permanent of a board state, with what it is. The oracle reads these words, never the engine's filter.
/// <paramref name="Mark"/> is the adjective a condition may ask for: flying, snow, blue or enchanted.</summary>
internal sealed record Thing(string Name, string Types, string Subtypes = "", int Power = 2, bool Tapped = false, string Mark = "")
{
    public bool Is(string word) =>
        Types.Split(' ').Contains(word, StringComparer.Ordinal) || Subtypes.Split(' ').Contains(word, StringComparer.Ordinal);
}

/// <summary>A board state a condition is judged in.</summary>
/// <param name="Label">What the state is, for a failure.</param>
/// <param name="Yours">The permanents "you" control besides the creature with the rule.</param>
/// <param name="Theirs">The permanents each opponent controls: what a condition about the defending player or the
/// battlefield reads, and nothing about "you" does (CR 109.5).</param>
internal sealed record World(string Label, Thing[]? Yours = null, Thing[]? Theirs = null)
{
    public int? Power { get; init; }
    public int Counters { get; init; }
    public string Attached { get; init; } = "";
    public bool Attacking { get; init; }
    public int Speed { get; init; }
    public string HostSubtype { get; init; } = "";

    /// <summary>The creature is an artifact besides.</summary>
    public bool HostArtifact { get; init; }
    public bool Poisoned { get; init; }
    public bool TheyArePoisoned { get; init; }
    public int YourGraveyard { get; init; }
    public int TheirGraveyard { get; init; }
    public bool Lessons { get; init; }
    public bool Instants { get; init; }
    public int YourCardTypes { get; init; }
    public int Casts { get; init; }
    public int NoncreatureCasts { get; init; }
    public int HistoricCasts { get; init; }
    public int InstantCasts { get; init; }
    public int Draws { get; init; }
    public int OtherSeats { get; init; } = 1;
    public int YourHand { get; init; } = 2;
    public int TheirHand { get; init; } = 2;
    public bool Blessing { get; init; }

    /// <summary>Who is the monarch: "you", "they" or nobody (CR 726.1).</summary>
    public string Monarch { get; init; } = "";

    public Thing[] Mine => Yours ?? [];
    public Thing[] Opponents => Theirs ?? [];
}

/// <summary>
/// CR 508.1c, 508.5, 509.1b, as the whole-line proof of the conditional restriction: the creature with a reading is put into each of
/// a list of board states, and the offer and the judge say whether it may attack, whether it may block and whether it may be
/// blocked. The expected answers are worked out from the printed words alone (<see cref="Holds"/>), over states that differ in
/// what is on whose side, so a reading that is widened, narrowed or turned round is a different answer somewhere.
/// </summary>
public sealed class ConditionalCombatRestrictionProof : WholeLineProof<ConditionalCombatRestrictionFamily>
{
    private const int HostPower = 4;

    private static Thing Creature(string subtype, int power = 2) => new($"Probe {subtype} {power}", "creature", subtype, power);

    private static readonly Thing Land = new("Probe Land", "land");
    private static readonly Thing Relic = new("Probe Relic", "artifact");
    private static readonly Thing Ship = new("Probe Ship", "artifact", "Spacecraft");
    private static readonly Thing Ashiok = new("Probe Ashiok", "planeswalker", "Ashiok");
    private static readonly Thing Jace = new("Probe Jace", "planeswalker", "Jace");

    /// <summary>The opponent's creature the blocks are asked against. It is put down after the attack is asked about, and
    /// is small: some cards with a reading cannot block a big creature besides.</summary>
    private static readonly Thing Enemy = new("Probe Enemy", "creature", "Elemental");

    private static readonly Thing[] Enablers =
    [
        Creature("Giant"), Creature("Minotaur"), Creature("Zombie"), Creature("Vampire"), Creature("Goblin"), Creature("Orc"),
        Creature("Wolf"), Creature("Werewolf"), Creature("Bear"), Creature("Elk", 3), Creature("Ox", 4), Creature("Boar", 5),
        Land, Land with { Name = "Probe Tapped Land", Tapped = true }, Relic, Ship, Ashiok, Jace,
        .. new[] { "Island", "Swamp", "Mountain", "Forest" }.Select(type => new Thing($"Probe {type}", "land", type)),
        Land with { Name = "Probe Snow Land", Mark = "snow" }, Land with { Name = "Probe Basic Land", Mark = "basic" }, Relic with { Name = "Probe Blue Relic", Mark = "blue" },
        new("Probe Ward", "enchantment"), Land with { Name = "Probe Enchanted Land", Mark = "enchanted" },
        Creature("Bird") with { Name = "Probe Flier", Mark = "flying" }, Creature("Knight"), Creature("Soldier"),
        .. new[] { 1, 3 }.Select(power => Creature("Cat", power)),
        .. new[] { 1, 2, 3 }.Select(power => Creature("Ape", power) with { Name = $"Probe Tapped Ape {power}", Tapped = true }),
    ];

    internal static readonly World[] Worlds =
    [
        new("nothing"),
        new("only the opponent's permanents", Theirs: Enablers),
        .. Enablers.Select(thing => new World($"you control {thing.Name}", [thing])),
        .. Enablers.Select(thing => new World($"they control {thing.Name}", Theirs: [thing])),
        new("you are poisoned") { Poisoned = true },
        new("they are poisoned") { TheyArePoisoned = true },
        new("you are the monarch") { Monarch = "you" },
        new("they are the monarch") { Monarch = "they" },
        new("four artifacts", [Relic, Relic, Relic, Relic]),
        new("three artifacts on their side", Theirs: [Relic, Relic, Relic]),
        new("two Islands apiece", [Land with { Subtypes = "Island" }, Land with { Subtypes = "Island" }],
            [Land with { Subtypes = "Island" }, Land with { Subtypes = "Island" }]),
        new("five opposing Islands", Theirs: [.. Enumerable.Repeat(Land with { Subtypes = "Island" }, 5)]),
        new("five Islands split between seats", [.. Enumerable.Repeat(Land with { Subtypes = "Island" }, 2)],
            [.. Enumerable.Repeat(Land with { Subtypes = "Island" }, 3)]),
        new("two Wolves you control", [Creature("Wolf"), Creature("Wolf")]),
        new("one Wolf you control", [Creature("Wolf")]),
        new("two Bears defending", Theirs: [Creature("Bear"), Creature("Bear")]),
        new("three Bears defending", Theirs: [Creature("Bear"), Creature("Bear"), Creature("Bear")]),
        new("one creature on each side besides the pair", [Creature("Bear")], [Creature("Boar")]),
        new("two Bears and a changeling", Theirs: [Creature("Bear"), Creature("Bear"), Creature("Shapeshifter") with { Mark = "changeling" }]),
        new("three diverse creatures defending", Theirs: [Creature("Bear"), Creature("Bird"), Creature("Boar")]),
        new("only the controller has no cards") { YourHand = 0 },
        new("only the opponent has no cards") { TheirHand = 0 },
        new("only the controller has one card") { YourHand = 1 },
        new("only the controller has three cards") { YourHand = 3 },
        new("only the controller has four cards") { YourHand = 4 },
        new("only the controller has five cards") { YourHand = 5 },
        new("only the controller has seven cards") { YourHand = 7 },
        new("only the controller has six cards") { YourHand = 6 },
        new("one creature cast") { Casts = 1 },
        new("one noncreature cast") { Casts = 1, NoncreatureCasts = 1 },
        new("one instant cast") { Casts = 1, NoncreatureCasts = 1, InstantCasts = 1 },
        new("one historic creature cast") { Casts = 1, HistoricCasts = 1 },
        new("two noncreature casts") { Casts = 2, NoncreatureCasts = 2 },
        new("one draw") { Draws = 1 },
        new("two draws") { Draws = 2 },
        new("city's blessing") { Blessing = true },
        new("two other creatures", [Creature("Bear"), Creature("Elk", 3)]),
        new("three other creatures", [Creature("Bear"), Creature("Elk", 3), Creature("Cat", 1)]),
        .. new[] { 6, 7, 8 }.Select(n => new World($"{n} lands", [.. Enumerable.Repeat(Land, n)])),
        .. new[] { "Giant", "Minotaur", "Zombie", "Vampire", "Wolf" }.Select(type => new World($"it is a {type}") { HostSubtype = type }),
        .. new[] { 0, 1, 2, 5, 6, 7 }.Select(power => new World($"power {power}") { Power = power }),
        .. new[] { 4, 5, 6 }.Select(n => new World($"{n} counters") { Counters = n }),
        new("it is an artifact") { HostArtifact = true },
        new("equipped") { Attached = "Equipment" },
        new("enchanted") { Attached = "Aura" },
        new("attacking alone") { Attacking = true },
        new("attacking with another", [Creature("Bear")]) { Attacking = true },
        new("speed three") { Speed = 3 },
        new("max speed") { Speed = 4 },
    ];

    private static readonly World[] GraveyardWorlds =
    [
        .. Enumerable.Range(1, 8).Select(n => new World($"you have {n} cards in your graveyard") { YourGraveyard = n }),
        .. Enumerable.Range(1, 8).Select(n => new World($"they have {n} cards in their graveyard") { TheirGraveyard = n }),
        .. Enumerable.Range(1, 4).Select(n => new World($"you have {n} Lessons in your graveyard") { YourGraveyard = n, Lessons = true }),
        new("eight instants in your graveyard") { YourGraveyard = 8, Instants = true },
        new("three card types in your graveyard") { YourGraveyard = 2, YourCardTypes = 3 },
        new("four card types in your graveyard") { YourGraveyard = 3, YourCardTypes = 4 },
    ];

    internal static IEnumerable<World> WorldsFor(IEnumerable<LineReading> readings) =>
        readings.Any(reading => reading.Parameters.Contains(" graveyard", StringComparison.Ordinal))
            ? Worlds.Concat(GraveyardWorlds) : Worlds;

    /// <summary>The conditions a reading could be taken for, beside the printed ones.</summary>
    private static readonly string[] Neighbours =
    [
        "you control another Giant", "you control a Giant", "you control a Vampire", "you control another Vampire",
        "you control a Goblin", "you control an Orc", "you control a Goblin or Orc", "you control another Wolf",
        "you control a Wolf or Werewolf", "you control another Wolf or Werewolf", "you control a land",
        "you control an untapped land", "you control an artifact", "you control a Spacecraft", "you control a planeswalker",
        "you control an Ashiok planeswalker", "you control another creature", "you control another creature with power 3 or greater",
        "you control another creature with power 4 or greater", "you control another creature with power 5 or greater",
        "you control another creature with power 4 or less", "you control no other creatures", "you control no other artifacts",
        "you control two or more creatures", "you control three or more creatures", "you control four or more creatures",
        "you control six or more lands", "you control seven or more lands", "you control eight or more lands",
        "it's equipped", "it's enchanted", "it's attacking alone", "its power is 5 or greater", "its power is 6 or greater",
        "its power is 7 or greater", "its power is 6 or less", "her power is 0 or less", "her power is 1 or less",
        "her power is 2 or less", "it has four or more +1/+1 counters on it", "it has five or more +1/+1 counters on it",
        "it has six or more +1/+1 counters on it", "you have max speed", "you're poisoned", "you're the monarch",
        "you control an Island", "you control a Mountain", "you control a Knight", "there's another creature on the battlefield",
        "there is a Mountain on the battlefield", "there is an Island on the battlefield", "defending player controls a land",
        "defending player controls an untapped land", "defending player controls a creature",
        "defending player controls a creature with power 3 or greater", "defending player controls an enchantment",
        "defending player controls an untapped creature with power 2 or less",
        "defending player controls an untapped creature with power 3 or greater",
    ];

    private static readonly string[] Forms =
    [
        "attack-block-unless", "attack-unless", "attack-if", "block-unless", "block-if", "unblockable-while",
        "unblockable-if", "unblockable-unless", "attack-block-if",
    ];

    protected override CardEntity Host(LineReading node) => node.Rest is { } face
        ? Faced(face, node)
        : new()
        {
            Name = PrintedSubject(node) == "This creature" ? "Fixture Bird" : PrintedSubject(node),
            TypeLine = "Creature — Bird",
        };

    private static string PrintedSubject(LineReading node) =>
        node.Self!.Split(" — ", StringSplitOptions.None)[^1];

    // A card of two faces whose creature face, named as the reading names it, prints the reading.
    private CardEntity Faced(string face, LineReading node)
    {
        var line = Family.TryRender(node) ?? "";
        var text = line.StartsWith($"{face}: ", StringComparison.Ordinal) ? line[(face.Length + 2)..] : line;
        return new CardEntity
        {
            Name = $"{face} // Fixture Errand",
            TypeLine = "Creature — Bird // Sorcery",
            Faces =
            [
                new CardEntityFace(face, TypeLine: "Creature — Bird", OracleText: text),
                new CardEntityFace("Fixture Errand", TypeLine: "Sorcery", OracleText: "Draw a card."),
            ],
        };
    }

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["face"] = node.Rest ?? "";
        scene.Facts["worlds"] = WorldsFor([node]).ToArray();
        scene.Facts["answers"] = ((World[])scene.Facts["worlds"]!)
            .Select(world => Line(world, Expected(node.Parameters, Fixture(world), world))).ToArray();
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var entity = Host(node);
        var observed = new List<string>();
        foreach (var world in (World[])scene.Facts["worlds"]!)
        {
            using var game = new TestGame();
            var def = CardDefinition.Creature(entity.Name, "{4}", HostPower, HostPower).WithSubtype(CardSubtype.Bird);
            var host = (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(def, game.Alice));
            if (!omitLine)
                ConditionalCombatRestrictionFamily.Give(node, entity, host, game.Services.Effects, 1, Family.TryRender(node)!);
            observed.Add(Line(world, Observe(game, game.Alice, game.Bob, host, world)));
        }

        scene.Facts["observed"] = observed.ToArray();
        // The face a line is printed on is part of the line, though no board state tells it.
        scene.Facts["printedOn"] = node.Rest ?? "";
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Xunit.Assert.Equal((string)scene.Facts["face"]!, (string)scene.Facts["printedOn"]!);
        Xunit.Assert.Equal((string[])scene.Facts["answers"]!, (string[])scene.Facts["observed"]!);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var original = Answers(node.Parameters);
        foreach (var parameters in Candidates(node.Parameters).Where(p => p != node.Parameters).Distinct())
        {
            var mutant = node with { Parameters = parameters };
            if (Family.TryRender(mutant) is not { } line || !mutant.Equals(Reread(mutant, line))) continue;
            if (SameRule(parameters, node.Parameters)) continue;
            if (Answers(parameters).SequenceEqual(original))
                throw new InvalidOperationException(
                    $"The board states answer \"{parameters}\" as they answer \"{node.Parameters}\": no state tells the two apart.");
            yield return mutant;
        }
    }

    private static bool SameRule(string one, string other) => Normal(one) == Normal(other);

    private static string Normal(string parameters)
    {
        // CR 611.3a: "if" and "as long as" say the same thing of a static restriction.
        parameters = parameters.Replace("unblockable-if;", "unblockable-while;", StringComparison.Ordinal);
        var split = parameters.IndexOf(';');
        if (split < 0) return parameters;
        var condition = parameters[(split + 1)..];
        var form = parameters[..(split + 1)];
        // The source is a creature when it declares an attack or block (CR 508.1a, 509.1a).
        if (condition == "you control another creature") return form + "you control 2 creatures";
        if (Several.Match(condition) is not { Success: true } several
            || several.Groups[1].Value != "you control" || several.Groups[5].Value != "creature") return parameters;
        var count = Array.IndexOf(Numbers, several.Groups[2].Success ? several.Groups[2].Value : several.Groups[3].Value);
        return $"{form}you control {count + (several.Groups[4].Success ? 1 : 0)} creatures";
    }

    private IEnumerable<string> Candidates(string parameters)
    {
        if (parameters.StartsWith("pair;", StringComparison.Ordinal))
            return [parameters.Replace("2 or greater", "3 or greater", StringComparison.Ordinal),
                parameters.Replace("a snow land", "a basic land", StringComparison.Ordinal)];
        var conditions = Neighbours.Concat(PoolConditions()).Distinct(StringComparer.Ordinal).ToArray();
        var split = parameters.IndexOf(';');
        if (split < 0)
            return Forms.Select(form => $"{form};you control another Giant");
        var form = parameters[..split];
        var condition = parameters[(split + 1)..];
        return Forms.Select(other => $"{other};{condition}")
            .Concat(conditions.Select(other => $"{form};{other}"))
            .Append("attack-block");
    }

    internal IEnumerable<string> PoolConditions() =>
        PoolReadings.Select(reading => reading.Parameters).Where(p => p.Contains(';') && !p.StartsWith("pair;", StringComparison.Ordinal))
            .Select(p => p[(p.IndexOf(';') + 1)..]).Distinct(StringComparer.Ordinal);

    private static string[] Answers(string parameters) =>
        [.. Worlds.Concat(GraveyardWorlds).Select(world => Line(world, Expected(parameters, Fixture(world), world)))];

    /// <summary>The fixture creature as the oracle sees it in a state.</summary>
    private static Thing Fixture(World world) =>
        new("Fixture", HostTypes("creature", world), $"Bird {world.HostSubtype}".TrimEnd(),
            (world.Power ?? HostPower) + world.Counters);

    internal static string HostTypes(string printed, World world) => world.HostArtifact ? $"{printed} artifact" : printed;

    internal static string Line(World world, (bool Attacks, bool Blocks, bool IsBlocked) answer) =>
        $"{world.Label}: attacks {answer.Attacks}, blocks {answer.Blocks}, can be blocked {answer.IsBlocked}";

    /// <summary>What the printed words say of the creature in a state. The attack is asked about before anything attacks
    /// and before the opponent's blocker is on the battlefield, and the blocks after.</summary>
    internal static (bool Attacks, bool Blocks, bool IsBlocked) Expected(string parameters, Thing host, World world)
    {
        if (parameters == "attack-block") return (false, false, true);
        if (parameters.Split(';') is ["pair", var pair, var paired])
        {
            var threshold = int.Parse(pair.Split(' ')[3], CultureInfo.InvariantCulture);
            return (true, true, !Holds(paired, host, world) || Enemy.Power < threshold);
        }
        var split = parameters.IndexOf(';');
        var condition = parameters[(split + 1)..];
        var attacking = Holds(condition, host, world with { Attacking = false });
        var blocking = Holds(condition, host, world with { Theirs = [.. world.Opponents, Enemy] });
        return parameters[..split] switch
        {
            "attack-block-unless" => (attacking, blocking, true),
            "attack-block-if" => (!attacking, !blocking, true),
            "attack-unless" => (attacking, true, true),
            "attack-if" => (!attacking, true, true),
            "block-unless" => (true, blocking, true),
            "block-if" => (true, !blocking, true),
            "unblockable-while" or "unblockable-if" => (true, true, !blocking),
            "unblockable-unless" => (true, true, blocking),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };
    }

    private static readonly string[] Numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight"];

    private static readonly Regex PowerTest = new(@"^(?:its|her|his) power is (\d+) or (greater|less)$");
    private static readonly Regex HandTest = new(@"^you have (\w+) or (more|fewer) cards in hand$");
    private static readonly Regex CounterTest = new(@"^it has (\w+) or more \+1/\+1 counters on it$");
    private static readonly Regex NoOther = new(@"^you control no other (\w+)s$");
    private static readonly Regex Several = new(@"^((?:you|defending player) controls?) (?:at least (\w+)|(\w+) or more) (other )?(\w+)s$");
    private static readonly Regex One = new(
        @"^(you|defending player) controls? (another|an?) (untapped )?(.+?)(?: with power (\d+) or (greater|less))?$");

    private static readonly Regex OnTheBattlefield = new(@"^there is an? (\w+) on the battlefield$");
    private static readonly Regex Graveyard = new(
        @"^(there are|defending player has|an opponent has) (\w+) or more (cards|Lesson cards|permanent cards|card types among cards) in (?:your|their) graveyard$");

    internal static bool Holds(string condition, Thing host, World world)
    {
        switch (condition)
        {
            case "it's equipped": return world.Attached == "Equipment";
            case "it's attacking": return world.Attacking;
            case "it's enchanted or equipped": return world.Attached.Length != 0;
            case "you've cast a creature spell this turn": return world.Casts > world.NoncreatureCasts;
            case "you've cast a noncreature spell this turn": return world.NoncreatureCasts > 0;
            case "you've cast an instant or sorcery spell this turn": return world.InstantCasts > 0;
            case "you've cast another spell this turn": return world.Casts > 0;
            case "you've cast a historic spell this turn": return world.HistoricCasts > 0;
            case "you've cast two or more spells this turn": return world.Casts >= 2;
            case "you've drawn two or more cards this turn": return world.Draws >= 2;
            case "a player has no cards in hand": return world.YourHand == 0 || world.TheirHand == 0;
            case "you have the city's blessing": return world.Blessing;
            case "an enchantment is on the battlefield":
                return world.Mine.Concat(world.Opponents).Concat(Also(world)).Concat(Veil(world.Mine)).Concat(Veil(world.Opponents))
                    .Any(t => t.Is("enchantment"));
            case "defending player controls the most creatures or is tied for the most":
                return world.Opponents.Count(t => t.Is("creature")) >= world.Mine.Count(t => t.Is("creature")) + 1;
            case "defending player controls three or more creatures that share a creature type":
                var creatures = world.Opponents.Where(t => t.Is("creature")).ToArray();
                return creatures.Count(t => t.Mark == "changeling") + creatures.Where(t => t.Mark != "changeling")
                    .GroupBy(t => t.Subtypes).Select(g => g.Count()).DefaultIfEmpty().Max() >= 3;
            case "it's enchanted": return world.Attached == "Aura";
            case "it's attacking alone": return world.Attacking && !world.Mine.Any(t => t.Is("creature"));
            case "you have max speed": return world.Speed == 4;
            case "you're poisoned": return world.Poisoned;
            case "defending player is poisoned": return world.TheyArePoisoned;
            case "you're the monarch": return world.Monarch == "you";
            case "defending player is the monarch": return world.Monarch == "they";
            case "there's another creature on the battlefield":
                return world.Mine.Concat(world.Opponents).Any(t => t.Is("creature"));
        }

        if (condition.StartsWith("you control more ", StringComparison.Ordinal))
        {
            var noun = condition.Split(' ')[3][..^1];
            return world.Mine.Append(host).Count(t => t.Is(noun)) > world.Opponents.Count(t => t.Is(noun));
        }
        if (condition == "there are five or more Islands on the battlefield")
            return world.Mine.Count(t => t.Is("Island")) + world.OtherSeats * world.Opponents.Count(t => t.Is("Island")) >= 5;
        if (OnTheBattlefield.Match(condition) is { Success: true } anywhere)
            return world.Mine.Concat(world.Opponents).Append(host).Any(t => t.Is(anywhere.Groups[1].Value));
        if (Graveyard.Match(condition) is { Success: true } graveyard)
        {
            var count = graveyard.Groups[3].Value switch
            {
                "card types among cards" => world.YourCardTypes > 0 ? world.YourCardTypes : Math.Min(world.YourGraveyard, 1),
                "Lesson cards" => world.Lessons ? world.YourGraveyard : 0,
                "permanent cards" => world.Lessons || world.Instants ? 0 : world.YourGraveyard - (world.YourCardTypes == 4 ? 1 : 0),
                _ => graveyard.Groups[1].Value == "there are" ? world.YourGraveyard : world.TheirGraveyard,
            };
            return count >= Array.IndexOf(Numbers, graveyard.Groups[2].Value);
        }
        if (PowerTest.Match(condition) is { Success: true } power)
            return Compare(host.Power, int.Parse(power.Groups[1].Value, CultureInfo.InvariantCulture), power.Groups[2].Value);
        if (HandTest.Match(condition) is { Success: true } hand)
        {
            var size = Array.IndexOf(Numbers, hand.Groups[1].Value);
            return hand.Groups[2].Value == "more" ? world.YourHand >= size : world.YourHand <= size;
        }
        if (CounterTest.Match(condition) is { Success: true } counters)
            return world.Counters >= Array.IndexOf(Numbers, counters.Groups[1].Value);
        if (NoOther.Match(condition) is { Success: true } none)
            return !world.Mine.Concat(Also(world)).Concat(Veil(world.Opponents)).Any(t => t.Is(none.Groups[1].Value));
        if (Several.Match(condition) is { Success: true } several)
        {
            var owned = several.Groups[1].Value == "you control" ? world.Mine.Concat(Also(world)).Concat(Veil(world.Opponents))
                : world.Opponents.Concat(Veil(world.Mine));
            if (several.Groups[1].Value == "you control" && !several.Groups[4].Success) owned = owned.Append(host);
            var noun = several.Groups[5].Value == "Wolve" ? "Wolf" : several.Groups[5].Value;
            return owned.Count(t => Is(t, noun))
                >= Array.IndexOf(Numbers, several.Groups[2].Success ? several.Groups[2].Value : several.Groups[3].Value);
        }
        if (One.Match(condition) is not { Success: true } one)
            throw new ArgumentException($"No expectation is written for \"{condition}\".");
        // The defending player's permanents never include the attacker (CR 508.5).
        var theirs = one.Groups[1].Value == "defending player";
        Thing[] candidates = theirs ? [.. world.Opponents, .. Veil(world.Mine)]
            : one.Groups[2].Value == "another" ? [.. world.Mine, .. Also(world), .. Veil(world.Opponents)]
            : [.. world.Mine, .. Also(world), .. Veil(world.Opponents), host];
        return candidates.Any(t =>
            (one.Groups[3].Value.Length == 0 || !t.Tapped)
            && one.Groups[4].Value.Split(" or ").Any(noun => Is(t, noun))
            && (!one.Groups[5].Success
                || Compare(t.Power, int.Parse(one.Groups[5].Value, CultureInfo.InvariantCulture), one.Groups[6].Value)));
    }

    // What "you" control besides the board's list: what is attached to the creature, and the Aura on an opponent's
    // enchanted permanent.
    private static IEnumerable<Thing> Also(World world) =>
        world.Attached switch
        {
            "Equipment" => [new Thing("Probe Blade", "artifact", "Equipment")],
            "Aura" => [new Thing("Probe Veil", "enchantment", "Aura")],
            _ => Enumerable.Empty<Thing>(),
        };

    // The Aura on an enchanted permanent is the other side's.
    private static IEnumerable<Thing> Veil(Thing[] hosts) =>
        hosts.Any(t => t.Mark == "enchanted") ? [new Thing("Probe Veil", "enchantment", "Aura")] : [];

    // One noun of a condition, with the article a second noun repeats: "a Knight or a Soldier", "a snow land".
    private static bool Is(Thing thing, string words)
    {
        var noun = words.StartsWith("a ", StringComparison.Ordinal) ? words[2..]
            : words.StartsWith("an ", StringComparison.Ordinal) ? words[3..]
            : words;
        if (noun.EndsWith(" planeswalker", StringComparison.Ordinal))
            return thing.Is("planeswalker") && thing.Is(noun[..noun.IndexOf(' ')]);
        return noun switch
        {
            "creature with flying" => thing.Is("creature") && thing.Mark == "flying",
            "snow land" => thing.Is("land") && thing.Mark == "snow",
            "blue permanent" => thing.Mark == "blue",
            "enchanted permanent" => thing.Mark == "enchanted",
            "artifact land" => thing.Is("artifact") && thing.Is("land"),
            "basic land" => thing.Is("land") && thing.Mark == "basic",
            "1/1 creature" => thing.Is("creature") && thing.Power == 1,
            _ => thing.Is(noun),
        };
    }

    private static bool Compare(int power, int value, string direction) =>
        direction == "greater" ? power >= value : power <= value;

    /// <summary>Puts <paramref name="host"/> into a state and asks the offer and the judge: may it attack, block a creature
    /// of <paramref name="foe"/>, and be blocked by one.</summary>
    internal static (bool Attacks, bool Blocks, bool IsBlocked) Observe(
        TestGame game, Player you, Player foe, Permanent host, World world, bool blueBlocker = false)
    {
        var effects = game.Services.Effects;
        // At more than two seats every other player has the same, so the answer is one for every defender.
        var others = game.Players.Where(p => !ReferenceEquals(p, you)).ToArray();
        var graveyardCard = world.Lessons ? "Introduction to Prophecy" : world.Instants ? "Opt" : "Forest";
        for (var i = 0; i < world.YourGraveyard; i++)
            game.Place(you, world.YourCardTypes > 0 && i == 0 ? "Ornithopter" : world.YourCardTypes == 4 && i == 2 ? "Opt" : graveyardCard,
                Core.Zones.ZoneType.Graveyard);
        foreach (var other in others)
        {
            for (var i = 0; i < world.TheirGraveyard; i++) game.Place(other, "Forest", Core.Zones.ZoneType.Graveyard);
            foreach (var thing in world.Opponents) Place(game, other, thing, you);
        }
        Permanent[] mine = [.. world.Mine.Select(thing => Place(game, you, thing, others[0]))];
        if (world.HostSubtype.Length > 0)
            effects.Register(TypeEffects.AddSubtype(host, Enum.Parse<CardSubtype>(world.HostSubtype)));
        if (world.HostArtifact) effects.Register(TypeEffects.AddType(host, CardType.Artifact));
        if (world.Power is { } power)
        {
            var more = power - host.GetEffectivePower();
            effects.Register(PtEffects.PumpUntilEndOfTurn(host, more, more));
        }

        if (world.Counters > 0) host.Counters.Add(CounterType.PlusOnePlusOne, world.Counters);
        if (world.Attached.Length > 0) Attach(game, you, world.Attached, host);
        if (world.Speed > 0)
            typeof(Player).GetProperty(nameof(Player.Speed))!.SetValue(you, world.Speed);
        using (game.Game.EnterScope())
        {
            if (world.Poisoned) you.AddPoisonCounters(1, byEffect: false);
            if (world.TheyArePoisoned)
                foreach (var other in others) other.AddPoisonCounters(1, byEffect: false);
            // The monarch is the opponent the attack is asked about (CR 726.1: there is at most one).
            if (world.Monarch.Length > 0) game.Game.BecomeMonarch(world.Monarch == "you" ? you : others[0]);
        }

        // A change of speed is no layer input: what is asked next must not come from before it.
        effects.BumpGeneration();

        var turn = game.Services.TurnState;
        for (var i = 0; i < world.Casts; i++)
            turn.RecordSpellCast(you, new HashSet<Core.ValueObjects.ManaColor>(), isNoncreatureSpell: i < world.NoncreatureCasts,
                isInstantOrSorcery: i < world.InstantCasts, isHistoric: i < world.HistoricCasts);
        for (var i = 0; i < world.Draws; i++) turn.RecordCardDrawn(you);
        ConditionArrangement.SetHand(game, you, world.YourHand);
        foreach (var other in others) ConditionArrangement.SetHand(game, other, world.TheirHand);
        if (world.Blessing) you.GainCitysBlessing();

        var attacks = CanAttack(game, host);
        var enemy = Place(game, foe, blueBlocker ? Enemy with { Mark = "blue" } : Enemy, you);
        var blocks = CanBlock(game, host, enemy);
        if (world.Attacking)
        {
            // The proposed-attack tests above already check legal declarations. For the block fixtures
            // put these creatures into combat without declaring them (CR 508.4c).
            var combat = LiveAttack.Declare(you, foe, []);
            combat.PutAttacking(host, Combat.AttackTarget.Player(foe));
            foreach (var attacker in mine.Where(t => t.IsEffectivelyCreature()))
                combat.PutAttacking(attacker, Combat.AttackTarget.Player(foe));
        }
        var isBlocked = CanBlock(game, enemy, host);
        return (attacks, blocks, isBlocked);
    }

    private static void Attach(TestGame game, Player you, string attachment, Permanent host)
    {
        var builder = attachment == "Equipment"
            ? CardDefinition.Artifact("Probe Blade", "{1}").WithSubtype(CardSubtype.Equipment)
            : CardDefinition.Enchantment("Probe Veil", "{1}").WithSubtype(CardSubtype.Aura);
        var attached = (Permanent)game.Place(you, (Permanent)DefinitionBuild.Build(builder, you));
        using var scope = game.Game.EnterScope();
        attached.AttachTo(host);
    }

    private static Permanent Place(TestGame game, Player player, Thing thing, Player enchanter)
    {
        var builder = thing.Types switch
        {
            "creature" => CardDefinition.Creature(thing.Name, thing.Mark == "blue" ? "{1}{U}" : "{2}", thing.Power, thing.Power),
            "land" => CardDefinition.Land(thing.Name),
            "artifact" => CardDefinition.Artifact(thing.Name, thing.Mark == "blue" ? "{U}" : "{2}"),
            "enchantment" => CardDefinition.Enchantment(thing.Name, "{2}"),
            "planeswalker" => CardDefinition.Planeswalker(thing.Name, "{3}", 3),
            _ => throw new ArgumentOutOfRangeException(nameof(thing), thing.Types, null),
        };
        if (thing.Subtypes.Length > 0) builder.WithSubtype(Enum.Parse<CardSubtype>(thing.Subtypes));
        if (thing.Mark == "snow") builder.WithSupertype(CardSupertype.Snow);
        if (thing.Mark == "basic") builder.WithSupertype(CardSupertype.Basic);
        if (thing.Mark == "changeling") builder.WithKeyword("Changeling");
        if (thing.Mark == "flying") builder.WithKeyword("Flying");
        var permanent = (Permanent)game.Place(player, (Permanent)DefinitionBuild.Build(builder, player));
        // The Aura is the other side's, so its host's controller has no enchantment by it.
        if (thing.Mark == "enchanted") Attach(game, enchanter, "Aura", permanent);
        if (thing.Tapped)
        {
            using var scope = game.Game.EnterScope();
            permanent.Tap();
        }

        return permanent;
    }
}
