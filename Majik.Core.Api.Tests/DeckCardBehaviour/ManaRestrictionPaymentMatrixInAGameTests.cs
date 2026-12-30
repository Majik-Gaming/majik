using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// Step 7.1 (#4598) — the CR 106.6 matrix in real games, the columns beside the
/// spell column of <see cref="ManaSpendRestrictionsInAGameTests"/>: for every
/// playable source of restricted mana, an activated ability its sentence does
/// not name (with the source untapped, and with its restricted mana already
/// floating) and an attack tax (CR 508.1g, neither a spell nor an ability).
/// Then the abilities a sentence does name are paid with that mana.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("every kind of payment a spending limit does not name is refused its mana, floating or not")]
public sealed class ManaRestrictionPaymentMatrixInAGameTests(ITestOutputHelper output)
{
    /// <summary>Copies of each source that make two or more restricted mana
    /// while its unrestricted lines make at most one: a {2} cost is payable
    /// only if restricted mana pays it. A source its line family plays takes
    /// the count from its printed lines (<see cref="CopiesOf"/>).</summary>
    private static readonly IReadOnlyDictionary<string, int> Copies = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Ancient Ziggurat"] = 2,
        ["Castle Garenbrig"] = 1,
        ["Cavern of Souls"] = 1,
        ["Delighted Halfling"] = 1,
        ["Eldrazi Temple"] = 1,
        ["Great Hall of the Biblioplex"] = 1,
        [Haven] = 2,
        ["Helga, Skittish Seer"] = 1,
        ["Lupinflower Village"] = 1,
        ["Mishra's Workshop"] = 1,
        [Orb] = 1,
        ["Pillar of Origins"] = 2,
        ["Pillar of the Paruns"] = 2,
        ["Plaza of Heroes"] = 1,
        ["Secluded Courtyard"] = 1,
        ["Snowfall"] = 1,
        ["Sunken Citadel"] = 1,
        ["Unclaimed Territory"] = 1,
    };

    private const string Equipment = "Sword of Fire and Ice"; // Equip {2}: an artifact's ability
    private const string Haven = "Haven of the Spirit Dragon";
    private const string Orb = "Orb of Dragonkind"; // {1}, {T}: a Forest pays the {1}

    public static TheoryData<string> Sources()
    {
        var data = new TheoryData<string>();
        foreach (var name in ManaSpendRestrictionsInAGameTests.Inventory()) data.Add(name);
        return data;
    }

    /// <summary>The sources whose words name no ability of the Sword: "activate an ability" and an artifact's abilities do.</summary>
    public static TheoryData<string> SourcesNotNamingTheEquip()
    {
        var data = new TheoryData<string>();
        foreach (var name in ManaSpendRestrictionsInAGameTests.Inventory())
        {
            if (!NamesTheEquip.IsMatch(Text(name))) data.Add(name);
        }

        return data;
    }

    private static readonly Regex NamesTheEquip =
        new(@"activate an ability(?:\.| or )|abilities of artifacts\.|ability of an artifact source\.");

    private static string Text(string name) => EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!;

    // One copy beside an unrestricted line, which would pay the {2} with a second copy, and of a legend (CR 704.5j).
    private static int CopiesOf(string source) => Copies.TryGetValue(source, out var copies) ? copies
        : EmbeddedCardRepository.Shared.GetByName(source)!.TypeLine.Contains("Legendary", StringComparison.Ordinal)
            || Text(source).Split('\n').Any(line => line.Contains(": Add ", StringComparison.Ordinal)
                && !line.Contains("Spend this mana only", StringComparison.Ordinal)) ? 1 : 2;

    private static string[] Board(string source, params string[] others) =>
        [.. Enumerable.Repeat(source, CopiesOf(source)), .. (source == "Snowfall" ? new[] { "Snow-Covered Island" } : []),
            .. (source == Orb ? new[] { "Forest" } : []), .. others];

    // What pays the restricted line's own mana price, where no restricted line is free of one.
    private static string[] Fuel(string source)
    {
        if (source == "Castle Garenbrig") return ["Forest", "Forest", "Forest", "Forest"];
        if (Copies.ContainsKey(source)) return [];
        var limited = Text(source).Split('\n').Where(line => line.Contains("Spend this mana only", StringComparison.Ordinal));
        return limited.All(line => line.StartsWith("{1}, {T}: Add ", StringComparison.Ordinal)) ? ["Forest"] : [];
    }

    private static ActivatedAbility NonMana(ICard card) =>
        card.Abilities.OfType<ActivatedAbility>().Single();

    internal static void SetStartingCitadelChoice(LiveTable table, string source)
    {
        // These payment probes begin after the land has entered and chosen a color.
        if (source == "Sunken Citadel")
            ColorChoice.Of(table.In(table.Alice, ZoneType.Battlefield, source))!.Choose(ManaColor.Green);
    }

    private static bool Offered(PromptDto p, ICard card, ActivatedAbility ability) =>
        p.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == card.InstanceId && a.AbilityId == ability.Id) == true;

    /// <summary>Activate one restricted mana ability of each copy of the source.</summary>
    private static int Float(LiveTable t, string source)
    {
        var activator = new ManaAbilityActivator(t.Facade.EventBus);
        // Castle Garenbrig's restricted line costs {2}{G}{G}: the Forests pay it.
        foreach (var forest in t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Forest").ToList())
            activator.ActivateManaAbility(forest.Abilities.OfType<ManaAbility>().First(), t.Alice);
        foreach (var card in t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == source).ToList())
        {
            var ability = card.Abilities.OfType<ManaAbility>()
                .FirstOrDefault(a => a.SpendRestriction is not null && a.CanActivate());
            if (ability is not null) activator.ActivateManaAbility(ability, t.Alice);
        }
        return t.Alice.ManaPool.Total;
    }

    [Fact]
    public void EveryRestrictedSource_IsInTheMatrix()
    {
        var inventory = ManaSpendRestrictionsInAGameTests.Inventory();

        Copies.Keys.Should().BeSubsetOf(inventory, "a row names a source in the class");
        inventory.Where(n => !Copies.ContainsKey(n) && !ManaSpendRestrictionsInAGameTests.PlayedByItsFamily(n)).Should()
            .BeEmpty("a new source of restricted mana joins the payment matrix");
    }

    [Theory]
    [MemberData(nameof(SourcesNotNamingTheEquip))]
    public async Task AnAbilityTheSentenceDoesNotName_IsNotPaidFromTheSource(string source)
    {
        // Two Havens can pay {2} with unrestricted colorless mana. Equip {1}{R}
        // requires the restricted line of one of them.
        var equipment = source == Haven ? "Cori-Steel Cutter" : Equipment;
        var t = LiveTable.Create(
            new Seat(Battlefield: Board(source, "Grizzly Bears", equipment), Library: ["Island", "Island", "Island"]),
            new Seat());
        SetStartingCitadelChoice(t, source);
        var artifact = t.In(t.Alice, ZoneType.Battlefield, equipment);
        var equip = NonMana(artifact);
        bool? offered = null;
        var sent = false;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0 || sent) return null;
            sent = true;
            offered = Offered(p, artifact, equip);
            return new ActivateAbilityCommand(artifact.InstanceId, equip.Id);
        }, maxTurns: 1);

        offered.Should().BeFalse($"{source}'s restricted mana can't pay an artifact's ability (CR 106.6)");
        ((Permanent)artifact).AttachedTo.Should().BeNull("the equip cost was not paid");
        t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == source).Cast<Permanent>()
            .Should().OnlyContain(c => !c.IsTapped, "a refused activation taps nothing (CR 734.1)");
    }

    [Theory]
    [MemberData(nameof(SourcesNotNamingTheEquip))]
    public async Task RestrictedManaAlreadyFloating_DoesNotPayAnAbilityTheSentenceDoesNotName(string source)
    {
        // The Island's {U} is the only unrestricted mana floating: {2} is
        // payable only if the source's floating mana pays part of it.
        var triggered = source == "Snowfall";
        var islandName = triggered ? "Snow-Covered Island" : "Island";
        string[] fuel = triggered ? [] : [.. Fuel(source), islandName];
        var t = LiveTable.Create(
            new Seat(Battlefield: Board(source, [.. fuel, "Grizzly Bears", Equipment]), Library: ["Island", "Island", "Island"]),
            new Seat());
        SetStartingCitadelChoice(t, source);
        if (triggered) t.ModeAnswer = 2; // Snowfall's {U}{U} option.
        var sword = t.In(t.Alice, ZoneType.Battlefield, Equipment);
        var island = t.In(t.Alice, ZoneType.Battlefield, islandName);
        var equip = NonMana(sword);
        var floated = 0;
        var before = -1;
        bool? offered = null;
        var step = 0;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            switch (step++)
            {
                case 0:
                    if (!triggered) floated = Float(t, source);
                    return new ActivateManaAbilityCommand(island.InstanceId, "U");
                case 1:
                    offered = Offered(p, sword, equip);
                    before = t.Alice.ManaPool.Total;
                    if (triggered) floated = t.Alice.ManaPool.Units.Count(u => u.Restriction is not null);
                    return new ActivateAbilityCommand(sword.InstanceId, equip.Id);
                default:
                    return null;
            }
        }, maxTurns: 1);

        output.WriteLine($"{source}: floated {floated}, offered {offered}; {string.Join("; ", t.Problems)}");
        floated.Should().BeGreaterThan(0, "the source's restricted mana is floating");
        before.Should().Be(floated + 1);
        offered.Should().BeFalse($"{source}'s floating mana can't pay the equip cost (CR 106.6)");
        ((Permanent)sword).AttachedTo.Should().BeNull("the equip cost was not paid");
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task AnAttackTax_IsNotPaidWithTheSourcesRestrictedMana(string source)
    {
        // CR 508.1g, 106.6 — a tax is neither a spell nor an ability.
        var t = LiveTable.Create(
            new Seat(Battlefield: Board(source, "Grizzly Bears"), Library: ["Island", "Island", "Island"]),
            new Seat(Battlefield: ["Propaganda"]));
        SetStartingCitadelChoice(t, source);
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        t.Attack.Add(bears.InstanceId);

        var floated = 0;
        t.Observe = prompt =>
        {
            if (source == Haven && t.AliceTurn && floated == 0 && prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
                floated = Float(t, source);
        };
        await t.RunAsync(_ => null, maxTurns: 1);

        if (source == Haven) floated.Should().Be(2, "only restricted mana from the tapped Havens can pay the tax");
        t.Bob.LifeTotal.Should().Be(20, $"{source}'s mana can't pay Propaganda's {{2}}");
    }

    [Fact]
    public async Task ARestrictionNamingLandAbilities_PaysALandsAbility()
    {
        // Sunken Citadel: "…only to activate abilities of land sources."
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Sunken Citadel", "Blinkmoth Nexus"], Library: ["Island", "Island", "Island"]),
            new Seat());
        SetStartingCitadelChoice(t, "Sunken Citadel");
        var nexus = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Blinkmoth Nexus");
        var floated = 0;
        var left = -1;
        var step = 0;
        t.Observe = _ => { if (left < 0 && t.StackCount > 0) left = t.Alice.ManaPool.Total; };

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            switch (step++)
            {
                case 0:
                    floated = Float(t, "Sunken Citadel");
                    var animate = nexus.Abilities.OfType<ActivatedAbility>().First();
                    return new ActivateAbilityCommand(nexus.InstanceId, animate.Id);
                default:
                    return null;
            }
        }, maxTurns: 1);

        floated.Should().Be(2);
        left.Should().Be(1, "one of the two restricted mana paid the Nexus's {1}");
    }
}
