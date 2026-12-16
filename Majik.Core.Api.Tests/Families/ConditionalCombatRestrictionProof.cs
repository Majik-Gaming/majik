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

/// <summary>A permanent of a board state, with what it is. The oracle reads these words, never the engine's filter.</summary>
internal sealed record Thing(string Name, string Types, string Subtypes = "", int Power = 2, bool Tapped = false)
{
    public bool Is(string word) =>
        Types.Split(' ').Contains(word, StringComparer.Ordinal) || Subtypes.Split(' ').Contains(word, StringComparer.Ordinal);
}

/// <summary>A board state a condition is judged in.</summary>
/// <param name="Label">What the state is, for a failure.</param>
/// <param name="Yours">The permanents "you" control besides the creature with the rule.</param>
/// <param name="Theirs">The permanents the opponent controls, which never count (CR 109.5).</param>
internal sealed record World(string Label, Thing[]? Yours = null, Thing[]? Theirs = null)
{
    public int? Power { get; init; }
    public int Counters { get; init; }
    public string Attached { get; init; } = "";
    public bool Attacking { get; init; }
    public int Speed { get; init; }
    public string HostSubtype { get; init; } = "";

    public Thing[] Mine => Yours ?? [];
    public Thing[] Opponents => Theirs ?? [];
}

/// <summary>
/// CR 508.1c, 509.1b, as the whole-line proof of the conditional restriction: the creature with a reading is put into each of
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

    private static readonly Thing[] Enablers =
    [
        Creature("Giant"), Creature("Minotaur"), Creature("Zombie"), Creature("Vampire"), Creature("Goblin"), Creature("Orc"),
        Creature("Wolf"), Creature("Werewolf"), Creature("Bear"), Creature("Elk", 3), Creature("Ox", 4), Creature("Boar", 5),
        Land, Land with { Name = "Probe Tapped Land", Tapped = true }, Relic, Ship, Ashiok, Jace,
    ];

    internal static readonly World[] Worlds =
    [
        new("nothing"),
        new("only the opponent's permanents", Theirs: Enablers),
        .. Enablers.Select(thing => new World($"you control {thing.Name}", [thing])),
        new("two other creatures", [Creature("Bear"), Creature("Elk", 3)]),
        new("three other creatures", [Creature("Bear"), Creature("Elk", 3), Creature("Cat", 1)]),
        .. new[] { 6, 7, 8 }.Select(n => new World($"{n} lands", [.. Enumerable.Repeat(Land, n)])),
        .. new[] { "Giant", "Minotaur", "Zombie", "Vampire", "Wolf" }.Select(type => new World($"it is a {type}") { HostSubtype = type }),
        .. new[] { 0, 1, 2, 5, 6, 7 }.Select(power => new World($"power {power}") { Power = power }),
        .. new[] { 4, 5, 6 }.Select(n => new World($"{n} counters") { Counters = n }),
        new("equipped") { Attached = "Equipment" },
        new("enchanted") { Attached = "Aura" },
        new("attacking alone") { Attacking = true },
        new("attacking with another", [Creature("Bear")]) { Attacking = true },
        new("speed three") { Speed = 3 },
        new("max speed") { Speed = 4 },
    ];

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
        "it has six or more +1/+1 counters on it", "you have max speed",
    ];

    private static readonly string[] Forms =
        ["attack-block-unless", "block-unless", "block-if", "unblockable-while", "unblockable-if"];

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self == "This creature" ? "Fixture Bird" : node.Self!,
        TypeLine = "Creature — Bird",
    };

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts["answers"] = Worlds.Select(world => Line(world, Expected(node.Parameters, Fixture(world), world))).ToArray();

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var entity = Host(node);
        var observed = new List<string>();
        foreach (var world in Worlds)
        {
            using var game = new TestGame();
            var def = CardDefinition.Creature(entity.Name, "{4}", HostPower, HostPower).WithSubtype(CardSubtype.Bird);
            var host = (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(def, game.Alice));
            if (!omitLine)
                ConditionalCombatRestrictionFamily.Give(node, entity, host, game.Services.Effects, 1, Family.TryRender(node)!);
            observed.Add(Line(world, Observe(game, game.Alice, game.Bob, host, world)));
        }

        scene.Facts["observed"] = observed.ToArray();
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        Xunit.Assert.Equal((string[])scene.Facts["answers"]!, (string[])scene.Facts["observed"]!);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var original = Answers(node.Parameters);
        foreach (var parameters in Candidates(node.Parameters).Where(p => p != node.Parameters).Distinct())
        {
            var mutant = node with { Parameters = parameters };
            if (Family.TryRender(mutant) is not { } line || !mutant.Equals(Family.Read(Host(mutant), line))) continue;
            // "if" and "as long as" say the same thing of a restriction (CR 611.3a): no mutant at all.
            if (SameRule(parameters, node.Parameters)) continue;
            if (Answers(parameters).SequenceEqual(original))
                throw new InvalidOperationException(
                    $"The board states answer \"{parameters}\" as they answer \"{node.Parameters}\": no state tells the two apart.");
            yield return mutant;
        }
    }

    private static bool SameRule(string one, string other) => Normal(one) == Normal(other);

    private static string Normal(string parameters) => parameters.Replace("unblockable-if;", "unblockable-while;", StringComparison.Ordinal);

    private IEnumerable<string> Candidates(string parameters)
    {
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
        PoolReadings.Select(reading => reading.Parameters).Where(p => p.Contains(';'))
            .Select(p => p[(p.IndexOf(';') + 1)..]).Distinct(StringComparer.Ordinal);

    private static string[] Answers(string parameters) =>
        [.. Worlds.Select(world => Line(world, Expected(parameters, Fixture(world), world)))];

    /// <summary>The fixture creature as the oracle sees it in a state.</summary>
    private static Thing Fixture(World world) =>
        new("Fixture", "creature", $"Bird {world.HostSubtype}".TrimEnd(), (world.Power ?? HostPower) + world.Counters);

    internal static string Line(World world, (bool Attacks, bool Blocks, bool IsBlocked) answer) =>
        $"{world.Label}: attacks {answer.Attacks}, blocks {answer.Blocks}, can be blocked {answer.IsBlocked}";

    /// <summary>What the printed words say of the creature in a state.</summary>
    internal static (bool Attacks, bool Blocks, bool IsBlocked) Expected(string parameters, Thing host, World world)
    {
        if (parameters == "attack-block") return (false, false, true);
        var split = parameters.IndexOf(';');
        var holds = Holds(parameters[(split + 1)..], host, world);
        return parameters[..split] switch
        {
            "attack-block-unless" => (holds, holds, true),
            "block-unless" => (true, holds, true),
            "block-if" => (true, !holds, true),
            "unblockable-while" or "unblockable-if" => (true, true, !holds),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };
    }

    private static readonly string[] Numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight"];

    private static readonly Regex PowerTest = new(@"^(?:its|her|his) power is (\d+) or (greater|less)$");
    private static readonly Regex CounterTest = new(@"^it has (\w+) or more \+1/\+1 counters on it$");
    private static readonly Regex NoOther = new(@"^you control no other (\w+)s$");
    private static readonly Regex Several = new(@"^you control (\w+) or more (\w+)s$");
    private static readonly Regex One = new(@"^you control (another|an?) (untapped )?(.+?)(?: with power (\d+) or (greater|less))?$");

    internal static bool Holds(string condition, Thing host, World world)
    {
        switch (condition)
        {
            case "it's equipped": return world.Attached == "Equipment";
            case "it's enchanted": return world.Attached == "Aura";
            case "it's attacking alone": return world.Attacking && !world.Mine.Any(t => t.Is("creature"));
            case "you have max speed": return world.Speed == 4;
        }

        if (PowerTest.Match(condition) is { Success: true } power)
            return Compare(host.Power, int.Parse(power.Groups[1].Value, CultureInfo.InvariantCulture), power.Groups[2].Value);
        if (CounterTest.Match(condition) is { Success: true } counters)
            return world.Counters >= Array.IndexOf(Numbers, counters.Groups[1].Value);
        if (NoOther.Match(condition) is { Success: true } none)
            return !world.Mine.Any(t => t.Is(none.Groups[1].Value));
        if (Several.Match(condition) is { Success: true } several)
            return world.Mine.Append(host).Count(t => t.Is(several.Groups[2].Value)) >= Array.IndexOf(Numbers, several.Groups[1].Value);
        if (One.Match(condition) is not { Success: true } one)
            throw new ArgumentException($"No expectation is written for \"{condition}\".");
        var noun = one.Groups[3].Value;
        return (one.Groups[1].Value == "another" ? world.Mine : world.Mine.Append(host)).Any(t =>
            (one.Groups[2].Value.Length == 0 || !t.Tapped)
            && (noun.EndsWith(" planeswalker", StringComparison.Ordinal)
                ? t.Is("planeswalker") && t.Is(noun[..noun.IndexOf(' ')])
                : noun.Split(" or ").Any(t.Is))
            && (!one.Groups[4].Success
                || Compare(t.Power, int.Parse(one.Groups[4].Value, CultureInfo.InvariantCulture), one.Groups[5].Value)));
    }

    private static bool Compare(int power, int value, string direction) =>
        direction == "greater" ? power >= value : power <= value;

    /// <summary>Puts <paramref name="host"/> into a state and asks the offer and the judge: may it attack, block a creature
    /// of <paramref name="foe"/>, and be blocked by one.</summary>
    internal static (bool Attacks, bool Blocks, bool IsBlocked) Observe(
        TestGame game, Player you, Player foe, Permanent host, World world)
    {
        var effects = game.Services.Effects;
        var enemy = Place(game, foe, new Thing("Probe Enemy", "creature", "Elemental", 3));
        // At more than two seats every other player's permanents are beside the point (CR 109.5).
        foreach (var other in game.Players.Where(p => !ReferenceEquals(p, you)))
            foreach (var thing in world.Opponents) Place(game, other, thing);
        Permanent[] mine = [.. world.Mine.Select(thing => Place(game, you, thing))];
        if (world.HostSubtype.Length > 0)
            effects.Register(TypeEffects.AddSubtype(host, Enum.Parse<CardSubtype>(world.HostSubtype)));
        if (world.Power is { } power)
        {
            var more = power - host.GetEffectivePower();
            effects.Register(PtEffects.PumpUntilEndOfTurn(host, more, more));
        }

        if (world.Counters > 0) host.Counters.Add(CounterType.PlusOnePlusOne, world.Counters);
        if (world.Attached.Length > 0) Attach(game, you, world.Attached, host);
        if (world.Speed > 0)
            typeof(Player).GetProperty(nameof(Player.Speed))!.SetValue(you, world.Speed);
        // A change of speed is no layer input: what is asked next must not come from before it.
        effects.BumpGeneration();

        var attacks = CanAttack(game, host);
        var blocks = CanBlock(game, host, enemy);
        if (world.Attacking)
            LiveAttack.Declare(you, foe, [host, .. mine.Where(t => t.IsEffectivelyCreature())]);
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

    private static Permanent Place(TestGame game, Player player, Thing thing)
    {
        var builder = thing.Types switch
        {
            "creature" => CardDefinition.Creature(thing.Name, "{2}", thing.Power, thing.Power),
            "land" => CardDefinition.Land(thing.Name),
            "artifact" => CardDefinition.Artifact(thing.Name, "{2}"),
            "planeswalker" => CardDefinition.Planeswalker(thing.Name, "{3}", 3),
            _ => throw new ArgumentOutOfRangeException(nameof(thing), thing.Types, null),
        };
        if (thing.Subtypes.Length > 0) builder.WithSubtype(Enum.Parse<CardSubtype>(thing.Subtypes));
        var permanent = (Permanent)game.Place(player, (Permanent)DefinitionBuild.Build(builder, player));
        if (thing.Tapped)
        {
            using var scope = game.Game.EnterScope();
            permanent.Tap();
        }

        return permanent;
    }
}
