using Majik.Core.Cards.Types;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of a mana line that pays life or energy, limits what its mana is spent on, or adds one mana for each
/// permanent counted. The line is read here from its printed words, apart from the engine's readers.
/// </summary>
internal static partial class PricedManaGames
{
    [GeneratedRegex(@"^(?<cost>.+?): Add (?<out>[^.]+)\.(?: Spend this mana only to (?<words>[^.]+)\.)?\z")]
    private static partial Regex Line();

    internal static bool Plays(string printed) => Line().Match(printed) is { Success: true } line
        && (line.Groups["words"].Success || line.Groups["cost"].Value.Contains("Pay ", StringComparison.Ordinal)
            || line.Groups["out"].Value.Contains(" for each ", StringComparison.Ordinal));

    internal static async Task Play(string name, string printed, Variant variant = Variant.Plain)
    {
        var line = Line().Match(printed);
        line.Success.Should().BeTrue(printed);
        var cost = Cost.Of(line.Groups["cost"].Value);
        var output = line.Groups["out"].Value;
        var words = line.Groups["words"].Success ? line.Groups["words"].Value : null;
        if (output.IndexOf(" for each ", StringComparison.Ordinal) is var each and > 0)
        {
            await PlayForEach(name, cost, output[1].ToString(), output[(each + " for each ".Length)..], variant);
            return;
        }

        var anyOne = Regex.Match(output, @"^(one|two|three) mana of any (?:one )?color\z");
        var options = anyOne.Success
            ? "WUBRG".Select(c => new string(c, anyOne.Groups[1].Value switch { "one" => 1, "two" => 2, _ => 3 })).ToArray()
            : output.Split([", or ", " or ", ", "], StringSplitOptions.None).Select(o => o.Replace("{", "").Replace("}", "")).ToArray();
        foreach (var option in options)
        {
            await PaysAndAdds(name, cost, option, words, options.Length, variant);
            if (words is not null) await SpendsAsPrinted(name, cost, option, words, variant);
        }

        if (cost.Life > 1 || cost.Energy > 0) await RefusedWithoutItsPrice(name, cost, options[0], variant);
    }

    private sealed record Cost(string Mana, int Life, int Energy)
    {
        public static Cost Of(string text)
        {
            var mana = Regex.Match(text, @"^\{([0-9]+)\}").Groups[1].Value;
            var life = Regex.Match(text, @"Pay ([0-9]+) life").Groups[1].Value;
            return new(mana.Length == 0 ? "" : new string('C', int.Parse(mana)), life.Length == 0 ? 0 : int.Parse(life),
                Regex.Matches(text, @"\{E\}").Count);
        }
    }

    private static (TestGame Game, Player You, Permanent Source) Set(string name, Cost cost, Variant variant)
    {
        var game = Table.New(variant);
        var table = Table.Of(game);
        var source = table.Put(name);
        source.ClearSummoningSickness();
        if (cost.Energy > 0) table.You.GainEnergy(cost.Energy);
        if (cost.Mana.Length > 0) game.AddMana(table.You, cost.Mana);
        return (game, table.You, source);
    }

    private static ManaAbility Ability(Permanent source, Cost cost, string option, bool limited) =>
        source.EffectiveAbilities.OfType<ManaAbility>().Where(a => a.ManaGenerated == ManaCost.Parse(option)
                && a.TapsAsCost && (a.SpendRestriction is not null) == limited
                && Costs(a, cost))
            .Should().ContainSingle($"{source.Name} prints one way to add {option} for this cost").Subject;

    private static bool Costs(ManaAbility a, Cost cost) => (a.ExtraCost?.Life ?? 0) == cost.Life
        && (a.ExtraCost?.Energy ?? 0) == cost.Energy && (a.ExtraCost?.Mana?.TotalValue ?? 0) == cost.Mana.Length;

    private static async Task PaysAndAdds(string name, Cost cost, string option, string? words, int choices, Variant variant)
    {
        var (game, you, source) = Set(name, cost, variant);
        using var _ = game;
        var (life, energy) = (you.LifeTotal, you.EnergyCounters);
        var ability = Ability(source, cost, option, words is not null);
        source.EffectiveAbilities.OfType<ManaAbility>()
            .Count(a => Costs(a, cost)
                && (a.SpendRestriction is not null) == (words is not null) && (cost.Life > 0 || cost.Energy > 0 || words is not null))
            .Should().Be(choices, $"{name} offers each printed choice once and no other at this cost");

        (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();

        you.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(option)), $"{name} adds exactly {option} (CR 605.1a)");
        you.ManaPool.Units.Should().OnlyContain(unit => (unit.Restriction != null) == (words != null), "CR 106.6");
        (life - you.LifeTotal, energy - you.EnergyCounters).Should().Be((cost.Life, cost.Energy), "CR 119.4, 107.14");
        source.IsTapped.Should().BeTrue("{T} is part of the cost (CR 107.5)");
        game.Services.Stack.GetAll().Should().BeEmpty("a mana ability does not use the stack (CR 605.3b)");
        game.Players.Where(p => p != you).Should().OnlyContain(p => p.ManaPool.IsEmpty && p.LifeTotal == 20);

        // Tapped, it takes no price again (CR 602.5b).
        if (cost.Energy > 0) you.GainEnergy(cost.Energy);
        var before = (you.LifeTotal, you.EnergyCounters, you.ManaPool.Counts);
        await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, ability));
        (you.LifeTotal, you.EnergyCounters, you.ManaPool.Counts).Should().Be(before);
    }

    private static async Task RefusedWithoutItsPrice(string name, Cost cost, string option, Variant variant)
    {
        var (game, you, source) = Set(name, cost with { Energy = 0 }, variant);
        using var _ = game;
        if (cost.Life > 1) you.LoseLife(you.LifeTotal - (cost.Life - 1));
        var ability = source.EffectiveAbilities.OfType<ManaAbility>().First(a => a.ManaGenerated == ManaCost.Parse(option)
            && Costs(a, cost));
        var life = you.LifeTotal;

        (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeFalse("CR 118.3, 119.4");

        (source.IsTapped, you.LifeTotal, you.ManaPool.IsEmpty).Should().Be((false, life, true));
    }

    private const string Changeling = "Skeletal Changeling";

    // What the printed words name and what they do not: a spell of each, and an ability's source of each where they name
    // abilities. A changeling is every creature type (CR 702.73a), so it stands for each creature type a limit names.
    private static readonly IReadOnlyDictionary<string, (string Spell, string Other, string? Source, string? OtherSource)> Probes =
        new Dictionary<string, (string, string, string?, string?)>(StringComparer.Ordinal)
        {
            ["cast a creature spell"] = ("Grizzly Bears", "Mind Stone", null, null),
            // The source names Goblin (CR 205.3m); a Bear is a creature of another type.
            ["cast a creature spell of the chosen type"] = ("Goblin Piker", "Grizzly Bears", null, null),
            ["cast creature spells"] = ("Grizzly Bears", "Mind Stone", null, null),
            ["cast a legendary spell"] = ("Thalia, Guardian of Thraben", "Grizzly Bears", null, null),
            ["cast legendary spells"] = ("Jhoira, Weatherlight Captain", "Mind Stone", null, null),
            ["cast a multicolored spell"] = ("Bloodbraid Elf", "Grizzly Bears", null, null),
            ["cast an instant or sorcery spell"] = ("Divination", "Mind Stone", null, null),
            ["cast instant and/or sorcery spells"] = ("Divination", "Mind Stone", null, null),
            ["cast an artifact spell"] = ("Darksteel Ingot", "Centaur Courser", null, null),
            ["cast artifact spells"] = ("Darksteel Ingot", "Centaur Courser", null, null),
            ["cast an Elf creature spell"] = ("Llanowar Elves", "Grizzly Bears", null, null),
            ["cast an Ally spell"] = (Changeling, "Grizzly Bears", null, null),
            ["cast a Sliver spell"] = (Changeling, "Grizzly Bears", null, null),
            ["cast a Knight or Equipment spell"] = (Changeling, "Grizzly Bears", null, null),
            ["cast a Ninja or Turtle spell"] = (Changeling, "Grizzly Bears", null, null),
            ["cast Dwarf, Equipment, and Saga spells"] = (Changeling, "Grizzly Bears", null, null),
            ["cast a Mount spell"] = (Changeling, "Grizzly Bears", null, null),
            ["cast Mount or Vehicle spells"] = ("Smuggler's Copter", "Mind Stone", null, null),
            ["cast a Lesson or Shrine spell"] = ("Introduction to Prophecy", "Mind Stone", null, null),
            ["cast an artifact spell or activate an ability"] = ("Darksteel Ingot", "Centaur Courser", Changeling, null),
            ["cast an artifact spell or to activate an ability"] = ("Darksteel Ingot", "Centaur Courser", Changeling, null),
            ["cast a colorless spell or to activate an ability"] = ("Mind Stone", "Grizzly Bears", Changeling, null),
            ["cast an artifact spell or activate an ability of an artifact source"] =
                ("Darksteel Ingot", "Centaur Courser", "Mind Stone", Changeling),
            ["cast artifact spells or activate abilities of artifacts"] =
                ("Darksteel Ingot", "Centaur Courser", "Mind Stone", Changeling),
            ["cast a Dinosaur spell or activate an ability of a Dinosaur source"] = (Changeling, "Grizzly Bears", Changeling, "Mind Stone"),
            ["cast an Ally spell or activate an ability of an Ally source"] = (Changeling, "Grizzly Bears", Changeling, "Mind Stone"),
            ["cast an Elemental spell or activate an ability of an Elemental"] = (Changeling, "Grizzly Bears", Changeling, "Mind Stone"),
            ["cast a Hero spell or to activate an ability of a Hero source"] = (Changeling, "Grizzly Bears", Changeling, "Mind Stone"),
            ["cast Myr spells or activate abilities of Myr"] = (Changeling, "Grizzly Bears", Changeling, "Mind Stone"),
            ["cast a Cleric, Rogue, Warrior, or Wizard spell or to activate an ability of a Cleric, Rogue, Warrior, or Wizard"] =
                (Changeling, "Grizzly Bears", Changeling, "Mind Stone"),
            ["cast colorless Eldrazi spells or activate abilities of colorless Eldrazi"] =
                ("Eldrazi Mimic", "Mind Stone", "Endbringer", "Mind Stone"),
        };

    // The ability each source is asked for, and its mana cost.
    private static readonly IReadOnlyDictionary<string, string> Sources = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Changeling] = "1B",
        ["Mind Stone"] = "1",
        ["Endbringer"] = "CC",
    };

    private static async Task SpendsAsPrinted(string name, Cost cost, string option, string words, Variant variant)
    {
        var rider = words.EndsWith(", and that spell can't be countered", StringComparison.Ordinal);
        var limit = rider ? words[..words.LastIndexOf(", and ", StringComparison.Ordinal)] : words;
        const string activationFirst = "activate an ability or ";
        var uses = limit.StartsWith(activationFirst, StringComparison.Ordinal)
            ? limit[activationFirst.Length..] + " or activate an ability" : limit;
        Probes.TryGetValue(uses, out var probe).Should().BeTrue($"\"{limit}\" needs its probes here");

        // A spell the words do not name takes none of it, and is cast once unrestricted mana stands in (CR 106.6).
        var (refusedGame, refusedYou, refusedSource) = Set(name, cost, variant);
        Name(refusedSource, limit);
        using (refusedGame)
        {
            await refusedGame.ActAsync(refusedYou,
                new PriorityAction.ActivateManaAbility(refusedSource, Ability(refusedSource, cost, option, limited: true)));
            refusedGame.SetTurn(refusedYou);
            var other = refusedGame.Place(refusedYou, probe.Other, ZoneType.Hand);
            refusedGame.AddMana(refusedYou, Rest(probe.Other, option));
            (await refusedGame.CastAsync(refusedYou, other)).Should().BeFalse($"{probe.Other} is no spell of \"{limit}\"");
            refusedGame.AddMana(refusedYou, option);
            (await refusedGame.CastAsync(refusedYou, other)).Should().BeTrue("unrestricted mana pays it");
            refusedYou.ManaPool.Units.Count(unit => unit.Restriction != null).Should().Be(option.Length,
                "none of the limited mana was spent");
        }

        var (game, you, source) = Set(name, cost, variant);
        using var _ = game;
        Name(source, limit);
        await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, Ability(source, cost, option, limited: true)));
        game.SetTurn(you);
        var spell = game.Place(you, probe.Spell, ZoneType.Hand);
        game.AddMana(you, Rest(probe.Spell, option));
        (await game.CastAsync(you, spell)).Should().BeTrue($"{probe.Spell} is a spell of \"{limit}\"");
        you.ManaPool.Units.Count(unit => unit.Restriction != null).Should().BeLessThan(option.Length, "the limited mana paid for it");
        if (rider)
        {
            var foe = game.Players.First(p => p != you);
            var counter = game.Place(foe, "Counterspell", ZoneType.Hand);
            game.AddMana(foe, "UU");
            (await game.CastAsync(foe, counter, game.Services.Stack.Top!)).Should().BeTrue();
            await game.ResolveAsync();
            await game.ResolveAsync();
            spell.Zone.Should().Be(ZoneType.Battlefield, "it can't be countered (CR 701.6)");
        }

        if (probe.Source is not { } allowed) return;
        await SpendsOnAnAbility(name, cost, option, allowed, taken: true, variant);
        if (probe.OtherSource is { } refused) await SpendsOnAnAbility(name, cost, option, refused, taken: false, variant);
    }

    // The type the source chose as it entered; the entry itself is the as-enters family's game.
    private static void Name(Permanent source, string limit)
    {
        if (limit.EndsWith("of the chosen type", StringComparison.Ordinal))
            Majik.Core.Effects.CreatureTypes.Write(source, CardSubtype.Goblin);
    }

    private static async Task SpendsOnAnAbility(string name, Cost cost, string option, string other, bool taken, Variant variant)
    {
        var (game, you, source) = Set(name, cost, variant);
        using var _ = game;
        var asked = (Permanent)game.Place(you, other);
        asked.ClearSummoningSickness();
        var mana = Sources[other];
        var ability = asked.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<Majik.Core.Costs.ManaCostCost>()
            .Any(c => c.Cost == ManaCost.Parse(mana)));
        await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, Ability(source, cost, option, limited: true)));
        game.SetTurn(you);
        game.AddMana(you, Unpaid(mana.Select(c => char.IsDigit(c) ? new string('1', c - '0') : c.ToString()), option));

        (await game.ActivateAsync(you, ability)).Should().Be(taken, $"{name}'s limited mana and {other}'s ability (CR 106.6)");

        var left = you.ManaPool.Units.Count(unit => unit.Restriction != null);
        if (taken) left.Should().BeLessThan(option.Length);
        else left.Should().Be(option.Length);
    }

    // The probe's cost less what the limited mana pays of it: a pip of its colour, else generic mana.
    private static string Rest(string probe, string option) => Unpaid(
        Regex.Matches(EmbeddedCardRepository.Shared.GetByName(probe)!.ManaCost!, @"\{([0-9]+|[WUBRGC])\}")
            .Select(m => int.TryParse(m.Groups[1].Value, out var n) ? new string('1', n) : m.Groups[1].Value), option);

    // The cost written one symbol for each mana, "1" for generic.
    private static string Unpaid(IEnumerable<string> cost, string option)
    {
        var symbols = string.Concat(cost).ToList();
        foreach (var unit in option)
            if (!symbols.Remove(unit)) symbols.Remove('1');
        return new string([.. symbols.Select(s => s == '1' ? 'C' : s)]);
    }

    // What one more of each counted noun is.
    private static readonly IReadOnlyDictionary<string, string> Counted = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Elf you control"] = "Llanowar Elves",
        ["Elf on the battlefield"] = "Llanowar Elves",
        ["Swamp you control"] = "Swamp",
        ["basic Swamp you control"] = "Swamp",
        ["Forest you control"] = "Forest",
        ["creature you control"] = "Grizzly Bears",
        ["creature you control with defender"] = "Wall of Stone",
        ["artifact you control"] = "Mind Stone",
        ["enchantment you control"] = "Glorious Anthem",
        ["Food you control"] = "Golden Egg",
        ["Clue you control"] = "Candy Trail",
        ["Locus on the battlefield"] = "Cloudpost",
    };

    private static async Task PlayForEach(string name, Cost cost, string symbol, string noun, Variant variant)
    {
        Counted.TryGetValue(noun, out var filler).Should().BeTrue($"\"{noun}\" needs its probe here");
        var none = await Added(mine: 0, theirs: 0);
        var mine = await Added(mine: 3, theirs: 0);
        var theirs = await Added(mine: 0, theirs: 2);

        (mine - none).Should().Be(3, $"{name} counts each {noun} (CR 608.2h)");
        (theirs - none).Should().Be(noun.Contains(" you control", StringComparison.Ordinal) ? 0 : 2);

        async Task<int> Added(int mine, int theirs)
        {
            var (game, you, source) = Set(name, cost, variant);
            using var _ = game;
            var foe = game.Players.First(p => p != you);
            for (var i = 0; i < mine; i++) game.Place(you, filler!);
            for (var i = 0; i < theirs; i++) game.Place(foe, filler!);
            // Beside it a land may print "{T}: Add {C}." (Cabal Stronghold).
            var ability = source.EffectiveAbilities.OfType<ManaAbility>()
                .Where(a => a.TapsAsCost && (a.ExtraCost?.Mana?.TotalValue ?? 0) == cost.Mana.Length && (a.HasCountedTapOutput || a.IsDynamic))
                .Should().ContainSingle($"{name} prints one counted mana ability").Subject;

            var activated = await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, ability));

            var added = you.ManaPool.Units.Count();
            if (added > 0) you.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(new string(symbol[0], added))));
            if (activated) source.IsTapped.Should().BeTrue();
            return added;
        }
    }
}
