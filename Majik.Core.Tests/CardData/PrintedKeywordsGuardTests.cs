using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Rules;
using Xunit;
using Xunit.Abstractions;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #3839 — the class guard. Every card has the keyword abilities it prints
/// (CR 702), read from the card data, with their printed parameters. On main
/// the embedded seed carried no keyword list, so a card had only the keyword
/// markers its factory typed by hand.
/// </summary>
[Trait("Category", "Guard")]
public sealed class PrintedKeywordsGuardTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Implemented cards whose built keywords still differ from the
    /// card data, each with the issue that tracks it. May only shrink.</summary>
    private static readonly Dictionary<string, string> KnownMismatches = new(StringComparer.Ordinal)
    {
    };

    [Fact]
    public void EveryImplementedCard_HasThePrintedKeywordsOfItsCardData()
    {
        var withKeywords = 0;
        var missingBefore = 0;
        var noOracleText = 0;
        var mismatches = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var gainedByKeyword = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in ImplementedCardNames.All.Order(StringComparer.Ordinal))
        {
            var entity = Repo.GetByName(name);
            if (entity is null) continue;
            if (string.IsNullOrEmpty(entity.OracleText)) noOracleText++;
            var printed = KeywordBinder.PrintedKeywords(entity);
            if (printed.Count == 0) continue;
            withKeywords++;

            using var game = new TestGame();
            var owner = game.Alice;
            var s = game.Services;
            var card = game.Game.CreateCard(owner, name);

            var factoryOnly = NamedCardFactory.Create(name, game.Bob);
            var gained = printed.Where(k => Missing(factoryOnly, k)).ToList();
            if (gained.Count > 0) missingBefore++;
            foreach (var k in gained) gainedByKeyword[k.Name] = gainedByKeyword.GetValueOrDefault(k.Name) + 1;
            if (gained.Count > 0) output.WriteLine($"GAINED {name}: {string.Join(", ", gained.Select(k => k.Printed))}");

            var problems = printed.Where(k => Missing(card, k)).Select(k => k.Printed).ToList();
            var triggers = card.Abilities.OfType<TriggeredAbility>().ToArray();
            problems.AddRange(triggers
                .Where(t => t.KeywordName != null)
                .GroupBy(t => t.KeywordName!, StringComparer.OrdinalIgnoreCase)
                .Where(g => !string.Equals(g.Key, "Prowess", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(g.Key, CascadeHelper.Keyword, StringComparison.OrdinalIgnoreCase)
                    && !KeywordTriggers.RequiresValue(g.Key)
                    && (g.Key == SuspendAbility.Keyword ? g.Count() != 2 : g.Count() > 1))
                .Select(g => $"{g.Key} trigger x{g.Count()}"));
            // CR 702.85c: each printed instance is its own cast trigger.
            var cascade = printed.Count(k => k.Name == CascadeHelper.Keyword);
            var cascadeMarkers = card.Abilities.OfType<KeywordAbility>().Count(k => k.Keyword == CascadeHelper.Keyword);
            var cascadeTriggers = triggers.Count(t => t.KeywordName == CascadeHelper.Keyword);
            if (cascadeMarkers != cascade || cascadeTriggers != cascade)
                problems.Add($"Cascade prints {cascade} but builds {cascadeMarkers} markers and {cascadeTriggers} triggers");
            if (card is Creature)
            {
                problems.AddRange(ProwessProblems(triggers, printed.Count(k => k.Name == "Prowess"), s.Effects));
                if (!NumberedInstancesMatch(printed, card.Abilities))
                    problems.Add("numbered trigger or marker multiplicity differs from the printed values");
            }
            if (problems.Count > 0) mismatches[name] = string.Join("; ", problems);
        }

        output.WriteLine($"CLASS implemented cards printing keywords: {withKeywords}; missing one before the fix (factory only): {missingBefore}; implemented rows with no oracle text: {noOracleText}; mismatched now: {mismatches.Count}");
        foreach (var (n, p) in mismatches) output.WriteLine($"MISMATCH {n}: {p}");
        output.WriteLine("GAINED BY KEYWORD " + string.Join(", ", gainedByKeyword.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value}")));

        withKeywords.Should().BeGreaterThan(300, "the scan must reach the class");
        mismatches.Keys.Except(KnownMismatches.Keys).Should().BeEmpty(
            "every card has the keyword abilities it prints (CR 702)");
        KnownMismatches.Keys.Except(mismatches.Keys).Should().BeEmpty("a fixed card must leave the known list");
    }

    [Fact]
    public void PrintedCascadeUsesEachOccurrenceFromOracleText()
    {
        var row = new CardEntity
        {
            Keywords = "[\"Cascade\"]",
            OracleText = "Cascade, cascade\nCascade\nCascade",
        };

        KeywordBinder.PrintedKeywords(row).Select(k => k.Name)
            .Should().Equal(Enumerable.Repeat(CascadeHelper.Keyword, 4));
    }

    internal static bool NumberedInstancesMatch(IEnumerable<PrintedKeyword> printed, IEnumerable<IAbility> abilities)
    {
        var expected = printed.Where(k => KeywordTriggers.RequiresValue(k.Name) && k.Arg is >= 0)
            .Select(k => (k.Name, k.Arg)).ToArray();
        var actual = abilities.ToArray();
        return Counts(expected).SequenceEqual(Counts(actual.OfType<KeywordAbility>()
                .Where(m => KeywordTriggers.RequiresValue(m.Keyword)).Select(m => (m.Keyword, m.Arg))))
            && Counts(expected).SequenceEqual(Counts(actual.OfType<TriggeredAbility>()
                .Where(t => t.KeywordName is { } name && KeywordTriggers.RequiresValue(name))
                .Select(t => (t.KeywordName!, t.KeywordValue))));

        static IEnumerable<(string Name, int? Value)> Counts(IEnumerable<(string Name, int? Value)> values) =>
            values.Select(v => (v.Name.ToUpperInvariant(), v.Value)).Order();
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(1, 2, false)]
    [InlineData(3, 2, false)]
    [InlineData(2, 1, false)]
    [InlineData(2, 3, false)]
    public void NumberedGuardChecksExactMarkerAndTriggerCounts(int markers, int triggers, bool matches)
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var printed = PrintedKeywordLines.Parse("Bushido 2\nBushido 2");
        var abilities = Enumerable.Range(0, markers).Select(_ => (IAbility)new KeywordAbility("Bushido", bearer, game.Alice, 2))
            .Concat(Enumerable.Range(0, triggers).Select(_ => KeywordTriggers.Build("Bushido", bearer, game.Alice, 2)));
        NumberedInstancesMatch(printed, abilities).Should().Be(matches);
    }

    [Theory]
    [InlineData("Flying, ward {2147483648}")]
    [InlineData("Suspend 2147483648 —{W}, flying")]
    public void OversizedKeywordCostsDoNotYieldAPartialPrintedList(string text)
    {
        PrintedKeywordLines.Parse(text).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GaramiHasExactlyTwoPrintedSoulshiftFours(bool bindFromPrint)
    {
        using var game = new TestGame();
        const string name = "Forked-Branch Garami";
        var row = Repo.GetByName(name)!;
        var garami = bindFromPrint
            ? game.Place(game.Alice, new Creature("Soulshift binder fixture", "{3}{G}{G}", 4, 4))
            : game.Place(game.Alice, name);
        if (bindFromPrint) KeywordBinder.Bind((Permanent)garami, row, game.Alice, game.Services.Effects);
        var printed = KeywordBinder.PrintedKeywords(row);
        printed.Select(k => (k.Name, k.Arg)).Should().Equal(("Soulshift", (int?)4), ("Soulshift", (int?)4));
        NumberedInstancesMatch(printed, garami.Abilities).Should().BeTrue();

        var marker = garami.Abilities.OfType<KeywordAbility>().First(k => k.Keyword == "Soulshift");
        var trigger = garami.Abilities.OfType<TriggeredAbility>().First(t => t.KeywordName == "Soulshift");
        NumberedInstancesMatch(printed, garami.Abilities.Append(marker)).Should().BeFalse();
        NumberedInstancesMatch(printed, garami.Abilities.Append(trigger)).Should().BeFalse();
        NumberedInstancesMatch(printed, garami.Abilities.Where(a => !ReferenceEquals(a, marker))).Should().BeFalse();
        NumberedInstancesMatch(printed, garami.Abilities.Where(a => !ReferenceEquals(a, trigger))).Should().BeFalse();
    }

    [Theory]
    [InlineData("Bushido")]
    [InlineData("Bushido X")]
    [InlineData("Bushido -1")]
    [InlineData("Bushido 2—{W}")]
    [InlineData("Bushido 2147483648")]
    [InlineData("Soulshift")]
    [InlineData("Soulshift X")]
    [InlineData("Soulshift -1")]
    [InlineData("Soulshift 4—{W}")]
    [InlineData("Soulshift 2147483648")]
    public void UnsupportedPrintedValuesDoNotCreateAFixedTrigger(string text)
    {
        using var game = new TestGame();
        var bearer = game.Place(game.Alice, new Creature("Keyword binder fixture", "{1}{G}", 2, 2));
        KeywordBinder.Bind(bearer, new CardEntity { OracleText = text }, game.Alice, game.Services.Effects);
        bearer.Abilities.OfType<TriggeredAbility>().Should().NotContain(t => t.KeywordName == text.Split(' ')[0]);
    }

    // CR 702.45a — bushido is a creature's: another permanent that prints it has the keyword and no trigger.
    [Fact]
    public void ANoncreatureKeepsACreatureKeywordsMarkerWithoutItsTrigger()
    {
        using var game = new TestGame();
        var ring = (Permanent)game.Place(game.Alice, new Artifact("Fixture Ring", ""));
        KeywordBinder.Bind(ring, new CardEntity { OracleText = "Bushido 2" }, game.Alice, game.Services.Effects);
        ring.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Bushido" && k.Arg == 2);
        ring.Abilities.OfType<TriggeredAbility>().Should().NotContain(t => t.KeywordName == "Bushido");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    public void NumberedBuildersRequireAFixedNonnegativeValue(int? value)
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Action build = () => KeywordTriggers.Build("Bushido", bearer, game.Alice, value);
        Action grant = () => GrantedAbility.Keyword("Bushido", value);
        build.Should().Throw<ArgumentOutOfRangeException>();
        grant.Should().Throw<ArgumentOutOfRangeException>();
    }

    // CR 702.108b and #3871. All printed instances have their own trigger in the live game.
    private static IEnumerable<string> ProwessProblems(
        IEnumerable<TriggeredAbility> triggers, int printed, ContinuousEffectsService effects)
    {
        var prowess = triggers.Where(t => string.Equals(t.KeywordName, "Prowess", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (prowess.Length != printed)
            yield return $"Prowess trigger x{prowess.Length}, expected {printed}";
        if (prowess.Any(t => !ProwessFactory.PumpsOn(t, effects)))
            yield return "Prowess trigger bound to another layers service";
    }

    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(3, 0, 1)]
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 2)]
    public void ProwessGuardRequiresExactlyThePrintedCountOnTheLiveService(int live, int stale, int problems)
    {
        using var game = new TestGame();
        using var other = new TestGame();
        var bearer = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects;
        var triggers = Enumerable.Range(0, live + stale)
            .Select(i => ProwessFactory.Build(bearer, i < live ? effects : other.Services.Effects));

        ProwessProblems(triggers, printed: 2, effects).Should().HaveCount(problems);
    }

    private static bool Missing(ICard card, PrintedKeyword k)
    {
        var markers = card.Abilities.OfType<KeywordAbility>();
        // CR 702.178a. The printed ability is the static grant itself.
        if (k.Name == SpeedRules.MaxSpeed)
            return !card.Abilities.Any(a => KeywordAbility.NameOf(a) == SpeedRules.MaxSpeed);
        // CR 702.155: read ahead is its own ability, which the lore entry reads, not a keyword marker.
        if (k.Name == "Read ahead") return !card.Abilities.OfType<Majik.Core.CardData.Sagas.ReadAhead>().Any();
        if (k.Name.StartsWith("Protection from ", StringComparison.OrdinalIgnoreCase)
            && ProtectionQuality.Parse(k.Name) is { Count: > 0 } wanted
            && wanted.All(quality => quality.IsKnown))
        {
            // CR 702.16g: a grouped printed phrase can have separate markers, each with its own ability.
            if (KeywordEnforcement.EnforcedBy(card, k.Name) != KeywordEnforcement.ProtectionRule) return true;
            var marked = markers.Where(marker => marker.Keyword.StartsWith("Protection from ", StringComparison.OrdinalIgnoreCase))
                .SelectMany(marker => ProtectionQuality.Parse(marker.Keyword)).ToHashSet();
            return wanted.Any(quality => !marked.Contains(quality));
        }
        return !markers.Any(m =>
            (string.Equals(m.Keyword, k.Name, StringComparison.OrdinalIgnoreCase)
                || k.Name == "Enchant" && string.Equals(m.Keyword, k.Printed, StringComparison.Ordinal))
            && (k.Arg is null || m.Arg == k.Arg));
    }

    [Theory]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, false, true)]
    public void ColorProtectionNeedsBothEveryMarkerAndEveryAbility(bool grouped, bool blueMarker, bool blueAbility, bool missing)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Grizzly Bears");
        const string combined = "Protection from red and from blue";
        card.AddAbility(new KeywordAbility(grouped ? combined : "Protection from red", card, game.Alice));
        if (!grouped && blueMarker) card.AddAbility(new KeywordAbility("Protection from blue", card, game.Alice));
        card.AddAbility(new ProtectionAbility("red"));
        if (blueAbility) card.AddAbility(new ProtectionAbility("blue"));

        Missing(card, new PrintedKeyword(combined, null, null)).Should().Be(missing);
    }

    [Fact]
    public void PoolInventory_ByKeyword()
    {
        var byName = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rows = 0;
        foreach (var entity in Repo.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            var printed = PrintedKeywordLines.Parse(entity.OracleText);
            if (printed.Count == 0) continue;
            rows++;
            foreach (var k in printed)
            {
                var key = k.Name.StartsWith("Protection from", StringComparison.Ordinal) ? "Protection"
                    : k.Name.StartsWith("Hexproof from", StringComparison.Ordinal) ? "Hexproof from" : k.Name;
                byName[key] = byName.GetValueOrDefault(key) + 1;
            }
        }
        output.WriteLine($"POOL rows printing a keyword: {rows}");
        foreach (var (n, c) in byName.OrderByDescending(p => p.Value)) output.WriteLine($"  {n}: {c}");
        rows.Should().BeGreaterThan(5000);
    }

    [Theory]
    [InlineData("Flying, first strike, lifelink, protection from Demons and from Dragons",
        "Flying|First strike|Lifelink|Protection from Demons and from Dragons")]
    [InlineData("Sacrifice an artifact: Put a +1/+1 counter on this creature.\nModular 1 (This creature enters with a +1/+1 counter on it.)",
        "Modular 1")]
    [InlineData("Flash\nWard {2}\nWhen this creature enters, draw a card.", "Flash|Ward {2}")]
    [InlineData("Ward—Pay 3 life.", "Ward—Pay 3 life")]
    [InlineData("Flying, haste\nEscape—{2}{R}{R}, Exile three other cards from your graveyard. (You may cast this card from your graveyard for its escape cost.)",
        "Flying|Haste|Escape—{2}{R}{R}, Exile three other cards from your graveyard")]
    [InlineData("Protection from blue, from black, and from red", "Protection from blue, from black, and from red")]
    [InlineData("Flying, protection from blue, from black, and from red, vigilance",
        "Flying|Protection from blue, from black, and from red|Vigilance")]
    [InlineData("Annihilator 2", "Annihilator 2")]
    [InlineData("Hexproof from black\nTrample", "Hexproof from black|Trample")]
    [InlineData("Affinity for artifacts\nFlying", "Affinity for artifacts|Flying")]
    [InlineData("Equip {2}", "Equip {2}")]
    [InlineData("Swampcycling {2}", "Swampcycling {2}")]
    [InlineData("Kicker {1}{G}\nWhen this enters, if it was kicked, draw a card.", "Kicker {1}{G}")]
    [InlineData("Flying creatures you control get +1/+1.", "")]
    [InlineData("Haste\nThis creature attacks each combat if able.", "Haste")]
    [InlineData("Level up {2}\nLEVEL 1-3\n2/2\nFlying", "Level up {2}")]
    public void Parse_ReadsKeywordLinesOnly(string oracle, string expected)
    {
        string.Join("|", PrintedKeywordLines.Parse(oracle).Select(k => k.Printed)).Should().Be(expected);
    }

    /// <summary>
    /// #3871 — a line is a keyword line only when EVERY part of it is a
    /// keyword (CR 702.1). Each of these has a part that is a keyword and a
    /// part that is not, or grants keywords to something else, so none of
    /// them gives the card a keyword.
    /// </summary>
    [Theory]
    // Anthems: the keywords belong to other creatures (CR 611.3, 613.1f).
    [InlineData("Creatures you control have flying, vigilance, and lifelink.")]
    [InlineData("Other Humans you control get +1/+1 and have vigilance, menace, and haste.")]
    // Conditional statics: "has X as long as" is not the keyword (CR 702.1).
    [InlineData("This creature has flying, haste, and trample as long as you control an artifact.")]
    [InlineData("This creature has protection from blue, from black, and from red.")]
    [InlineData("As long as it's your turn, this creature has first strike, trample, and haste.")]
    // Equipment and Auras grant to the creature they're attached to (CR 301.5, 303.4).
    [InlineData("Equipped creature has flying, first strike, and lifelink.")]
    [InlineData("Enchanted creature gets +2/+2 and has trample, haste, and vigilance.")]
    // Ability words (CR 207.2c) followed by an ability that mentions keywords.
    [InlineData("Metalcraft — This creature has flying, lifelink, and vigilance as long as you control three or more artifacts.")]
    [InlineData("Landfall — Whenever a land you control enters, this creature gains haste, trample, and menace until end of turn.")]
    // Quoted grants: the quoted keyword is the other object's (CR 113.2c).
    [InlineData("Creature tokens you control have \"Flying\", haste, and \"Menace\".")]
    [InlineData("Each other creature you control has \"Ward {1}\", vigilance, and trample.")]
    // Keyword lists inside activated and triggered abilities (CR 602.1, 603.1).
    [InlineData("{1}{W}: This creature gains flying, vigilance, and lifelink until end of turn.")]
    [InlineData("{T}: Target creature gains flying, haste, and menace until end of turn.")]
    [InlineData("Whenever this creature attacks, it gains deathtouch, lifelink, and menace until end of turn.")]
    [InlineData("When this creature enters, target creature you control gains indestructible, hexproof, and haste until end of turn.")]
    [InlineData("Other creatures you control have “Flying\nProtection from blue, from black, and from red\nVigilance.”")]
    public void Parse_RejectsALineThatIsNotAllKeywords(string oracle)
    {
        PrintedKeywordLines.Parse(oracle).Select(k => k.Printed).Should().BeEmpty();
    }

    /// <summary>#3871 — keywords under a level band (CR 711.2) or a station
    /// threshold (CR 722) apply only at that level; reading stops there.</summary>
    [Theory]
    [InlineData("Level up {1}{W}\nLEVEL 2-6\n3/3\nFirst strike\nLEVEL 7+\n4/4\nDouble strike", "Level up {1}{W}")]
    [InlineData("Flying\nLevel up {2}\nLEVEL 4+\n6/6\nTrample, haste", "Flying|Level up {2}")]
    [InlineData("Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery.)\nSTATION 7+\nFlying, vigilance\n5/5", "Station")]
    [InlineData("Station\n8+ | Flying\nProtection from blue, from black, and from red", "Station")]
    public void Parse_StopsAtALevelOrStationBand(string oracle, string expected)
    {
        string.Join("|", PrintedKeywordLines.Parse(oracle).Select(k => k.Printed)).Should().Be(expected);
    }

    /// <summary>CR 702.88a. Rebound reads a typed marker. Card data labels carry no rules.</summary>
    [Fact]
    public void ReboundRequiresATypedMarker()
    {
        using var game = new TestGame();
        var owner = game.Alice;
        var fromData = NamedCardFactory.Create("Lightning Bolt", owner);
        fromData.AddAbility(new KeywordAbility("Rebound", fromData, owner) { FromCardData = true });
        var typed = NamedCardFactory.Create("Lightning Bolt", owner);
        typed.AddAbility(new KeywordAbility("Rebound", typed, owner));

        Majik.Core.Keywords.Rebound.Has(fromData).Should().BeFalse();
        Majik.Core.Keywords.Rebound.Has(typed).Should().BeTrue();
        KeywordMarkers.IsLabelOnly(fromData, fromData.Abilities.OfType<KeywordAbility>().Single()).Should().BeTrue(
            "nothing reads or builds rebound from a marker bound from the card data");
        var flying = new KeywordAbility("Flying", fromData, owner) { FromCardData = true };
        KeywordMarkers.IsLabelOnly(fromData, flying).Should().BeFalse("combat reads flying from the marker");
    }

    [Theory]
    [InlineData("Modular 1", 1)]
    [InlineData("Ward {2}", 2)]
    [InlineData("Annihilator 2", 2)]
    public void Parse_KeepsTheNumber(string oracle, int arg)
    {
        PrintedKeywordLines.Parse(oracle).Single().Arg.Should().Be(arg);
    }
}
