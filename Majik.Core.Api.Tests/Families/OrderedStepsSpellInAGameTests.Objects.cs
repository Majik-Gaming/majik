using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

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

    [GeneratedRegex(@"^target creature(?: you control)? gets (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: plus gains (?<k>[a-z ]+?))? until end of turn(?: for each clue you control)?$")]
    private static partial Regex Pumps();

    [GeneratedRegex(@"^creatures you control(?<flying> with flying)? get (?<p>\+\d+)/(?<t>\+\d+)(?: plus gains (?<k>[a-z ]+?))? until end of turn$")]
    private static partial Regex PumpsTheTeam();

    [GeneratedRegex(@"^put (?<n>a|two) \+1/\+1 counters? on (?:(?<one>(?:up to one )?target creature(?: you control)?)|(?<each>each creature you control))$")]
    private static partial Regex Counters();

    [GeneratedRegex(@"^tap (?:up to one )?target creature$")]
    private static partial Regex Taps();

    [GeneratedRegex(@"^(?:(?<it>it|that creature)|target (?<noun>artifact or creature|creature|permanent)(?: you control)?|(?<team>creatures you control)) gains? (?<k>[a-z ]+?(?: plus [a-z ]+?)*) until end of turn$")]
    private static partial Regex Grants();

    private static bool Changes(string words) => Pumps().IsMatch(words) || PumpsTheTeam().IsMatch(words)
        || Counters().IsMatch(words) || Taps().IsMatch(words) || Grants().IsMatch(words);

    // CR 613.4c, 514.2: what a pump, a grant or a counter left behind, and what of it cleanup ends. A creature the other
    // side controls is on the table for the steps that name "you control", and gets nothing (CR 109.5).
    private static void AssertChanges(TestGame game, string line)
    {
        foreach (var words in Clauses(line))
        {
            if (!Changes(words) || Taps().IsMatch(words)) continue;
            var chosen = Chosen.TryGetValue(game, out var table) ? table : [];
            var mine = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().ToList();
            if (Counters().Match(words) is { Success: true } counter)
            {
                var given = counter.Groups["each"].Success ? mine : [.. chosen.Cast<Creature>()];
                given.Should().NotBeEmpty();
                given.Should().OnlyContain(c => c.Counters.Count(CounterType.PlusOnePlusOne) == Count(counter.Groups["n"].Value), words);
                Bystander(game).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
                continue;
            }

            if (Grants().Match(words) is { Success: true } grant)
            {
                var keywords = grant.Groups["k"].Value.Split(" plus ");
                var given = grant.Groups["team"].Success ? mine.Cast<Permanent>().ToList() : chosen;
                given.Should().NotBeEmpty();
                Assert.All(keywords, keyword => Assert.All(given, card => Assert.True(card.HasEffectiveKeyword(keyword), words)));
                Assert.All(keywords, keyword => Assert.False(Bystander(game).HasEffectiveKeyword(keyword), words));
                game.Services.Effects.ExpireEndOfTurn();
                Assert.All(keywords, keyword => Assert.All(given, card => Assert.False(card.HasEffectiveKeyword(keyword), words)));
                continue;
            }

            var single = Pumps().Match(words);
            var pump = single.Success ? single : PumpsTheTeam().Match(words);
            var affected = (single.Success ? chosen.Cast<Creature>().ToList() : mine)
                .Where(c => !pump.Groups["flying"].Success || CombatAbilities.HasFlying(c))
                .Where(c => c.Zone == ZoneType.Battlefield).ToList();
            if (!single.Success) affected.Should().NotBeEmpty();
            var others = Bystander(game);
            var (power, toughness) = (int.Parse(pump.Groups["p"].Value), int.Parse(pump.Groups["t"].Value));
            var keyword = pump.Groups["k"].Value is { Length: > 0 } k ? char.ToUpperInvariant(k[0]) + k[1..] : null;
            var during = affected.Select(c => (c.Power, c.Toughness)).ToList();
            var bystander = (others.Power, others.Toughness);
            if (pump.Groups["flying"].Success)
            {
                var otherFlyer = OtherFlyers.GetValue(game, _ => throw new InvalidOperationException(words));
                Assert.Equal((2, 2), (otherFlyer.GetEffectivePower(), otherFlyer.GetEffectiveToughness()));
                var grounded = mine.Where(c => !CombatAbilities.HasFlying(c)).ToList();
                grounded.Should().NotBeEmpty();
                Assert.All(grounded, c => Assert.Equal((c.BasePower, c.BaseToughness), (c.GetEffectivePower(), c.GetEffectiveToughness())));
            }
            if (keyword is not null)
            {
                affected.Should().OnlyContain(c => CombatAbilities.HasKeyword(c, keyword), words);
                CombatAbilities.HasKeyword(others, keyword).Should().BeFalse(words);
            }
            game.Services.Effects.ExpireEndOfTurn();
            during.Should().Equal(affected.Select(c => (c.Power + power, c.Toughness + toughness)), words);
            (others.Power, others.Toughness).Should().Be(bystander);
            if (keyword is not null) affected.Should().NotContain(c => CombatAbilities.HasKeyword(c, keyword), words);
        }
    }

    private static readonly ConditionalWeakTable<TestGame, Creature> Bystanders = [];
    private static readonly ConditionalWeakTable<TestGame, Permanent> OtherFlyers = [];

    private static Creature Bystander(TestGame game) =>
        Bystanders.GetValue(game, table => (Creature)Put(table, table.Bob, "Alpine Grizzly"));

    // CR 704.5f: a creature shrunk to no toughness dies only after the whole spell.
    private static IEnumerable<string> Shrunk(TestGame game, string line) =>
        from words in Clauses(line)
        let pump = Pumps().Match(words)
        where pump.Success
        from victim in Chosen.TryGetValue(game, out var table) ? table : []
        where victim.Zone != ZoneType.Battlefield && int.Parse(pump.Groups["t"].Value) < 0
        select $"destroy {victim.Name}";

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

    // A pump, a shrink or a grant to a target acts on an object, whatever it counts: the whole-card games put one there.
    [GeneratedRegex(@"\bcreatures?\b.* gets? [+-]\d|^target (?!player|opponent).+? gains [a-z]")]
    private static partial Regex Reshapes();

    private static bool AnnouncedXHandCast(string line) =>
        line.Contains(" deals X damage to ", StringComparison.Ordinal)
        && line.Contains(". You may cast a spell with mana value X or less ", StringComparison.Ordinal);

    private static bool ActsOnAnObject(string line) => AnnouncedXHandCast(line)
        || DividedSpellStepsInAGameTests.ReadsDivision(line) || Clauses(line).Any(words =>
        Removes().IsMatch(words) || Returns().IsMatch(words) || Deals().IsMatch(words) || Changes(words)
        || words is Chooses or Sweeps or UntapsTheTeam or TapsOpponents || Reshapes().IsMatch(words));

    [GeneratedRegex(@"(?: with | and |\. It has |\. They have )""[^""]*""(?<next> (?=[A-Z]))?")]
    private static partial Regex TokenQuote();

    // The quoted ability belongs to the created token. The spell's expected events count the token's creation.
    private static string[] Clauses(string printed)
    {
        if (IsTopSearch(printed) && printed.IndexOf(". ", StringComparison.Ordinal) is var end and > 0)
            return [printed[..end], .. Clauses(printed[(end + 2)..])];
        printed = TeamDurationFirst().Replace(printed, ". $1 plus gains $2 until end of turn");
        // "gains hexproof and indestructible" is one grant, not two steps.
        return TwoGrants().Replace(TokenQuote().Replace(printed, quote => quote.Groups["next"].Success ? ". " : "").TrimEnd('.').ToLowerInvariant(),
                " gains $1 plus ")
            .Replace(" and gains ", " plus gains ", StringComparison.Ordinal)
            .Split([" and ", ". then ", ", then ", ". ", ", and ", ", "], StringSplitOptions.None);
    }

    [GeneratedRegex(@"\. Until end of turn, (creatures you control get [+-]\d+/[+-]\d+) and gain ([a-z ]+)(?=\.$)", RegexOptions.IgnoreCase)]
    private static partial Regex TeamDurationFirst();

    [GeneratedRegex(@" gains ([a-z]+) and (?=[a-z]+ until end of turn)")]
    private static partial Regex TwoGrants();

    private const string UntapsTheTeam = "untap all creatures you control";
    private const string TapsOpponents = "tap all creatures your opponents control";

    private static bool PlayerOnly(string what) => what is "player or planeswalker" or "opponent or planeswalker";

    // The permanents the words name, on the table and chosen, before the spell is cast.
    private static void ArrangeObjects(TestGame game, string line)
    {
        var chosen = new List<Permanent>();
        Chosen.Add(game, chosen);
        var clauses = Clauses(line);
        foreach (var words in clauses)
        {
            if (CountedWords.Of(words) is { } counted && counted.Does(1).YourLife > 0)
                counted.Arrange(game);

            if (Changes(words))
            {
                // "It" is the creature an earlier step named.
                if (Grants().Match(words).Groups["it"].Success) continue;
                ArrangeChange(game, words, chosen);
                continue;
            }

            var removal = Removes().Match(words);
            var bounce = Returns().Match(words);
            var damage = Deals().Match(words);
            var match = removal.Success ? removal : bounce.Success ? bounce : damage.Success ? damage : null;
            if (words == UntapsTheTeam)
            {
                Put(game, game.Alice, "Grizzly Bears").Tap();
                Put(game, game.Bob, "Grizzly Bears").Tap();
                continue;
            }
            if (words == TapsOpponents)
            {
                foreach (var foe in game.Players.Skip(1)) Put(game, foe, "Runeclaw Bear");
                continue;
            }

            if (match is null)
            {
                if (words == Sweeps)
                {
                    if (clauses[0] == Sweeps)
                    {
                        foreach (var foe in game.Players.Skip(1)) Put(game, foe, "Grizzly Bears");
                        chosen.AddRange(game.Players.SelectMany(player => player.Zones.Battlefield.GetCards().Creatures()));
                    }
                    else chosen.Add(Put(game, game.Bob, "Grizzly Bears"));
                }
                continue;
            }

            var what = match.Groups["what"].Value;
            if (damage.Success && (damage.Groups["any"].Success || PlayerOnly(what)))
            {
                game.Script(game.Alice).QueueTargets([game.Bob]);
                continue;
            }

            var count = match.Groups["two"].Success ? 2 : 1;
            if (what == "card from a graveyard")
            {
                game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
                var card = game.Place(game.Players[^1], "Grizzly Bears", ZoneType.Graveyard);
                game.Script(game.Alice).QueueTargets([card]);
                // This target is not a permanent on the battlefield; the move is checked by the recorded event.
                GraveyardTarget.Add(game, card);
                continue;
            }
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

        // CR 701.26a: only the untapped members of the group will produce tap events.
        if (clauses.Contains(TapsOpponents))
            OpponentsToTap.Add(game, game.Players.Skip(1).SelectMany(player => player.Zones.Battlefield.GetCards().Creatures())
                .Where(creature => !creature.IsTapped).Select(creature => creature.Name).ToArray());
    }

    // A pump of positive numbers names the caster's creature, a shrink or a tap the other side's.
    private static void ArrangeChange(TestGame game, string words, List<Permanent> chosen)
    {
        Bystander(game);
        var pump = Pumps().Match(words);
        var shrinks = pump.Success && pump.Groups["t"].Value.StartsWith('-');
        if (PumpsTheTeam().Match(words) is { Success: true } team)
        {
            if (team.Groups["flying"].Success)
            {
                Put(game, game.Alice, "Wind Drake");
                Put(game, game.Alice, "Hill Giant"); // CR 611.2c: the caster's own creature outside the printed group
                OtherFlyers.Add(game, Put(game, game.Bob, "Wind Drake"));
            }
            else Put(game, game.Alice, "Hill Giant");
            return;
        }
        var grant = Grants().Match(words);
        if (grant.Groups["team"].Success || Counters().Match(words).Groups["each"].Success)
        {
            Put(game, game.Alice, "Hill Giant");
            return;
        }

        var victim = shrinks || Taps().IsMatch(words) ? Put(game, game.Bob, "Grizzly Bears")
            : Put(game, game.Alice, grant.Groups["noun"].Value == "artifact or creature" ? "Mind Stone" : "Hill Giant");
        chosen.Add(victim);
        game.Script(game.Alice).QueueTargets([victim]);
    }

    private static Permanent Put(TestGame game, Player player, string name) =>
        (Permanent)game.Place(player, name, ZoneType.Battlefield);

    private static readonly ConditionalWeakTable<TestGame, Card> GraveyardTarget = [];
    private static readonly ConditionalWeakTable<TestGame, string[]> OpponentsToTap = [];

    // What an instruction on an object does, added to the events; false for any other instruction.
    private static bool ObjectClause(string words, TestGame game, List<string> events)
    {
        // CR 701.26b: only the caster's creature is untapped. CR 725.2g: cast outside combat, so nothing is offered; the
        // offer is played by MercifulMandateInAGameTests.
        if (words == UntapsTheTeam) events.Add($"untap {game.Alice.Name}");
        if (words == TapsOpponents)
        {
            events.AddRange(OpponentsToTap.GetValue(game, _ => throw new InvalidOperationException(words))
                .Select(creature => $"tap {creature}"));
            return true;
        }
        if (words is UntapsTheTeam or "if it's a combat phase" or "you may end the combat phase") return true;

        if (words == Chooses)
        {
            // The only creature Alice controls in this game.
            events.Add("return Ornithopter");
            return true;
        }

        var chosen = Chosen.TryGetValue(game, out var table) ? table : [];
        if (Changes(words))
        {
            if (Taps().IsMatch(words)) events.AddRange(chosen.Select(victim => $"tap {victim.Name}"));
            return true;
        }

        if (words == Sweeps)
        {
            events.AddRange(chosen.Select(victim => $"destroy {victim.Name}"));
            return true;
        }

        var removal = Removes().Match(words);
        var bounce = Returns().Match(words);
        var damage = Deals().Match(words);
        if (removal.Success || bounce.Success)
        {
            var verb = bounce.Success ? "return" : removal.Groups["verb"].Value;
            if (removal.Groups["what"].Value == "card from a graveyard")
                events.Add($"{verb} {GraveyardTarget.GetValue(game, _ => throw new InvalidOperationException(words)).Name}");
            else events.AddRange(chosen.Select(victim => $"{verb} {victim.Name}"));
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
