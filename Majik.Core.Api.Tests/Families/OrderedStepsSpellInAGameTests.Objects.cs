using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The steps that act on an object: for each printed instruction a permanent it names is put on the table and
/// chosen, and what happens to it is worked out from the words (CR 608.2c).</summary>
public sealed partial class OrderedStepsSpellInAGameTests
{
    // A permanent for each printed target phrase. The damaged creature survives nothing: a lethal death follows the spell.
    private static readonly Dictionary<string, string> Victims = new(StringComparer.Ordinal)
    {
        ["creature"] = "Grizzly Bears",
        ["creature with flying"] = "Wind Drake",
        ["nonblack creature"] = "Grizzly Bears",
        ["tapped creature"] = "Grizzly Bears",
        ["attacking creature"] = "Grizzly Bears",
        ["attacking or blocking creature"] = "Grizzly Bears",
        ["creature with power 2 or less"] = "Grizzly Bears",
        ["creature with power 3 or greater"] = "Hill Giant",
        ["creature or enchantment"] = "Glorious Anthem",
        ["creature with power 4 or greater"] = "Craw Wurm",
        ["creature or planeswalker"] = "Grizzly Bears",
        ["creature or planeswalker with mana value 3 or greater"] = "Hill Giant",
        ["artifact"] = "Ornithopter",
        ["artifact with mana value 3 or less"] = "Ornithopter",
        ["artifact or creature"] = "Grizzly Bears",
        ["artifact or enchantment"] = "Glorious Anthem",
        ["enchantment"] = "Glorious Anthem",
        ["land"] = "Mountain",
        ["nonland permanent"] = "Glorious Anthem",
        ["permanent you control"] = "Grizzly Bears",
    };

    // CR 704.5g: a creature dealt lethal damage dies only after the whole spell.
    private static IEnumerable<string> Deaths(TestGame game, string line) =>
        from words in Clauses(line)
        let damage = Deals().Match(words)
        where damage.Success && !damage.Groups["any"].Success && !PlayerOnly(damage.Groups["what"].Value)
        from victim in Chosen.TryGetValue(game, out var table) ? table : []
        where victim is Creature creature && int.Parse(damage.Groups["n"].Value) >= creature.Toughness
        select $"destroy {victim.Name}";

    // Two copies of a name are not told apart, and need not be: both leave.
    private static readonly ConditionalWeakTable<TestGame, List<Permanent>> Chosen = [];

    [GeneratedRegex(@"^(?<verb>destroy|exile) (?<two>two )?target (?<what>[a-z0-9 ]+?)$")]
    private static partial Regex Removes();

    [GeneratedRegex(@"^return (?<two>up to two )?target (?<what>[a-z0-9 ]+?) to (?:its owner's hand|their owners' hands)$")]
    private static partial Regex Returns();

    [GeneratedRegex(@"^.+? deals (?<n>\d+) damage to (?:(?<any>any target)|target (?<what>[a-z0-9 ]+?))$")]
    private static partial Regex Deals();

    private const string Chooses = "return a creature you control to its owner's hand";
    private const string Sweeps = "destroy all creatures";

    private static bool ActsOnAnObject(string line) => Clauses(line).Any(words =>
        Removes().IsMatch(words) || Returns().IsMatch(words) || Deals().IsMatch(words) || words is Chooses or Sweeps);

    private static string[] Clauses(string printed) => printed.TrimEnd('.').ToLowerInvariant()
        .Split([" and ", ". then ", ", then ", ". ", ", and ", ", "], StringSplitOptions.None);

    private static bool PlayerOnly(string what) => what is "player or planeswalker" or "opponent or planeswalker";

    // The permanents the words name, on the table and chosen, before the spell is cast.
    private static void ArrangeObjects(TestGame game, string line)
    {
        var chosen = new List<Permanent>();
        Chosen.Add(game, chosen);
        foreach (var words in Clauses(line))
        {
            var removal = Removes().Match(words);
            var bounce = Returns().Match(words);
            var damage = Deals().Match(words);
            var match = removal.Success ? removal : bounce.Success ? bounce : damage.Success ? damage : null;
            if (match is null)
            {
                if (words == Sweeps) chosen.Add(Put(game, game.Bob, "Grizzly Bears"));
                continue;
            }

            var what = match.Groups["what"].Value;
            if (damage.Success && (damage.Groups["any"].Success || PlayerOnly(what)))
            {
                game.Script(game.Alice).QueueTargets([game.Bob]);
                continue;
            }

            var count = match.Groups["two"].Success ? 2 : 1;
            var owner = what == "permanent you control" ? game.Alice : game.Bob;
            var name = Victims[what.TrimEnd('s') is var one && Victims.ContainsKey(one) ? one : what];
            var victims = Enumerable.Range(0, count).Select(_ => Put(game, owner, name)).ToList();
            if (what == "tapped creature") victims.ForEach(victim => victim.Tap());
            if (what.StartsWith("attacking", StringComparison.Ordinal))
            {
                game.SetTurn(game.Bob);
                LiveAttack.Declare(game.Bob, game.Alice, [.. victims]);
            }
            chosen.AddRange(victims);
            game.Script(game.Alice).QueueTargets(victims);
        }
    }

    private static Permanent Put(TestGame game, Player player, string name) =>
        (Permanent)game.Place(player, name, ZoneType.Battlefield);

    // What an instruction on an object does, added to the events; false for any other instruction.
    private static bool ObjectClause(string words, TestGame game, List<string> events)
    {
        if (words == Chooses)
        {
            // The only creature Alice controls in this game.
            events.Add("return Ornithopter");
            return true;
        }

        var chosen = Chosen.TryGetValue(game, out var table) ? table : [];
        if (words == Sweeps)
        {
            events.Add($"destroy {chosen.Single().Name}");
            return true;
        }

        var removal = Removes().Match(words);
        var bounce = Returns().Match(words);
        var damage = Deals().Match(words);
        if (removal.Success || bounce.Success)
        {
            var verb = bounce.Success ? "return" : removal.Groups["verb"].Value;
            events.AddRange(chosen.Select(victim => $"{verb} {victim.Name}"));
            return true;
        }

        if (!damage.Success) return false;
        var amount = damage.Groups["n"].Value;
        if (damage.Groups["any"].Success || PlayerOnly(damage.Groups["what"].Value))
        {
            events.Add($"damage {game.Bob.Name} {amount}");
            events.Add($"life {game.Bob.Name} -{amount}");
        }
        else
        {
            var victim = chosen.Single();
            events.Add($"damage {victim.Name} {amount}");
        }

        return true;
    }
}
