using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

/// <summary>
/// #3892 — protection is ONE mechanism (CR 702.16). Every implemented card
/// that prints protection is bound from its card data
/// (<see cref="KeywordBinder"/>) to qualities the model reads, and no factory
/// hand-wires a <c>ProtectionAbility</c> for a printed keyword. Every quality a
/// factory grants as a literal ("red", "artifacts") is one the model reads.
/// Gaps are listed with their issue and the lists are shrink-only.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ProtectionQualityGuardTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    [Fact]
    public void EveryQualityAppliesToItsBearerAccordingToThatQuality()
    {
        using var game = new TestGame();
        var red = game.Place(game.Alice, new Creature("Red Warrior", "{2}{R}", 3, 4,
            subtypes: [CardSubtype.Human], supertypes: [CardSupertype.Snow]));
        var colorless = game.Place(game.Bob, new Artifact("Relic", "{1}"));
        var multicolored = game.Place(game.Bob, new Creature("Multicolored", "{R}{G}", 3, 3));

        foreach (var kind in typeof(ProtectionQuality).Assembly.GetTypes()
                     .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(ProtectionQuality))))
        {
            var ability = kind.Name switch
            {
                nameof(ProtectionQuality.OfColor) => new ProtectionAbility("red"),
                nameof(ProtectionQuality.AnyColor) => new ProtectionAbility("all colors"),
                nameof(ProtectionQuality.Colorless) => new ProtectionAbility("colorless"),
                nameof(ProtectionQuality.Multicolored) => new ProtectionAbility("multicolored"),
                nameof(ProtectionQuality.Monocolored) => new ProtectionAbility("monocolored"),
                nameof(ProtectionQuality.OfCardType) => new ProtectionAbility("creatures"),
                nameof(ProtectionQuality.OfSubtype) => new ProtectionAbility("humans"),
                nameof(ProtectionQuality.CreaturesWithoutSubtype) => new ProtectionAbility("non-Spirit creatures"),
                nameof(ProtectionQuality.OfSupertype) => new ProtectionAbility("snow"),
                nameof(ProtectionQuality.ManaValueAtLeast) => new ProtectionAbility("mana value 2 or greater"),
                nameof(ProtectionQuality.Everything) => new ProtectionAbility("everything"),
                nameof(ProtectionQuality.FromPlayer) => WithQuality(new ProtectionQuality.FromPlayer(game.Alice)),
                nameof(ProtectionQuality.Named) => WithQuality(new ProtectionQuality.Named(red.Name)),
                nameof(ProtectionQuality.SpellsOnly) => new ProtectionAbility("spells"),
                nameof(ProtectionQuality.SpellPredicate) => new ProtectionAbility("test predicate", _ => true),
                nameof(ProtectionQuality.Abilities) => new ProtectionAbility("abilities"),
                nameof(ProtectionQuality.Unknown) => new ProtectionAbility("mana value above two"),
                _ => throw new InvalidOperationException($"Add a self-protection fixture for {kind.Name}."),
            };
            var quality = ability.Qualities.Should().ContainSingle().Which;
            quality.GetType().Should().Be(kind);

            foreach (var bearer in new Permanent[] { red, colorless, multicolored })
            {
                bearer.AddAbility(ability);
                Protection.IsProtectedFrom(bearer, bearer).Should().Be(quality.Matches(bearer),
                    "{0} should apply to its own bearer, {1}, according to its characteristics", kind.Name, bearer.Name);
                bearer.RemoveAbility(ability);
            }
        }

        static ProtectionAbility WithQuality(ProtectionQuality quality)
        {
            // The text parser cannot bind a chosen player or card name.
            var ability = new ProtectionAbility("test quality");
            var qualities = (List<ProtectionQuality>)ability.Qualities;
            qualities[0] = quality;
            return ability;
        }
    }

    /// <summary>Printed qualities the model does not read yet. Shrink-only.</summary>
    private static readonly Dictionary<string, int> UnreadPrinted = new(StringComparer.OrdinalIgnoreCase)
    {
        // Emrakul, the World Anew — needs "cast this turn" on permanents.
        ["permanents that were cast this turn"] = 3995,
    };

    /// <summary>Factories that still construct the printed protection
    /// themselves, with the reason. Shrink-only.</summary>
    private static readonly Dictionary<string, int> HandWiredPrinted = new(StringComparer.OrdinalIgnoreCase)
    {
        // Its "spells" half is the factory's predicate until the permanent half is read.
        ["Emrakul, the World Anew"] = 3995,
    };

    private static IEnumerable<(string Name, string Token)> PrintedProtection()
    {
        foreach (var name in ImplementedCardNames.All)
        {
            if (Repo.GetByName(name) is not { } entity) continue;
            foreach (var kw in KeywordBinder.PrintedKeywords(entity))
            {
                if (!kw.Printed.StartsWith("Protection from ", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var token in ProtectionQuality.Tokens(kw.Printed["Protection ".Length..]))
                    yield return (name, token);
            }
        }
    }

    [Fact]
    public void EveryPrintedProtection_OfAnImplementedCard_IsAQualityTheModelReads()
    {
        var printed = PrintedProtection().ToList();
        printed.Should().Contain(p => p.Name == "Yawgmoth, Thran Physician" && p.Token == "Humans");

        var unread = printed.Where(p => !ProtectionQuality.ParseOne(p.Token).IsKnown)
            .Select(p => p.Token).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        unread.Except(UnreadPrinted.Keys, StringComparer.OrdinalIgnoreCase).Should().BeEmpty(
            "a printed protection quality is read by ProtectionQuality, or listed with an issue");
        UnreadPrinted.Keys.Except(unread, StringComparer.OrdinalIgnoreCase).Should().BeEmpty(
            "the list is shrink-only: remove a quality the model now reads");
    }

    [Fact]
    public void NoFactory_HandWiresTheProtectionItPrints()
    {
        var printers = PrintedProtection().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var offenders = new List<string>();
        foreach (var (names, code) in FactorySources())
        {
            // Any spelling: qualified, aliased, target-typed into a declared
            // ProtectionAbility, or through a helper that returns one. A card
            // that prints protection names no ProtectionAbility in its code.
            if (!AnyProtectionAbility.IsMatch(StripComments(code))) continue;
            offenders.AddRange(names.Where(printers.Contains));
        }
        offenders.Except(HandWiredPrinted.Keys, StringComparer.OrdinalIgnoreCase).Should().BeEmpty(
            "the printed protection comes from the card data (KeywordBinder), not a factory");
        HandWiredPrinted.Keys.Except(offenders, StringComparer.OrdinalIgnoreCase).Should().BeEmpty(
            "the list is shrink-only");
    }

    private static readonly Regex AnyProtectionAbility = new(@"\bProtectionAbility\b", RegexOptions.Compiled);

    /// <summary>A protection read: the per-quality helpers, the abilities
    /// themselves, their qualities, a "Protection from ..." keyword string,
    /// or a parsed quality.</summary>
    private static readonly Regex ProtectionRead = new(
        @"HasProtectionFrom\w*\s*\(|OfType<\s*(?:[\w.]+\.)?ProtectionAbility\s*>|\b(?:is|as)\s+(?:[\w.]+\.)?ProtectionAbility\b|\.Qualities\b|""Protection from |\bProtectionQuality\s*\.\s*Parse",
        RegexOptions.Compiled);

    /// <summary>A definition's keyword and grant constructors name the protection quality they give.</summary>
    private static readonly Regex ProtectionGrantedAsData = new(
        @"\bEffectDef\.Grant\([^()""]*""Protection from [^""]*""\)|\bnew AbilityDef\.Keyword\(""Protection from [^""]*""\)",
        RegexOptions.Compiled);

    /// <summary>The files that may read protection, with why. Exact: a file
    /// leaves when it no longer reads. Everything else asks
    /// <see cref="Protection.IsProtectedFrom"/>.</summary>
    private static readonly Dictionary<string, string> MayReadProtection = new(StringComparer.Ordinal)
    {
        ["Rules/Protection.cs"] = "the one predicate",
        ["Abilities/ProtectionAbility.cs"] = "the ability: its own qualities and description",
        ["Rules/PlayerStaticAbilities.cs"] = "a player's protection grants, read by the predicate",
        ["Rules/Targetability.cs"] = "the targetability predicate (#5299): parses \"hexproof from\" qualities in the same vocabulary; protection itself it asks of Protection.IsProtectedFrom",
        ["CardData/KeywordBinder.cs"] = "binds printed protection from the card data, skipping qualities already bound",
        ["CardText/Families/IntrinsicColorProtectionFamily.cs"] = "reads printed color qualities into typed frames; it makes no game decisions",
        ["Definitions/ProtectionGrantDef.cs"] = "binds the printed quality a definition grants; game decisions still use the predicate",
        ["CardData/Parsing/PrintedKeywordLines.cs"] = "keeps a comma-separated protection quality list inside its printed keyword",
        ["Abilities/KeywordGrants.cs"] = "the names of the keywords a grant may give, 'Protection from red' among them; it reads no quality of a permanent",
        ["Abilities/KeywordNames.cs"] = "keyword-name parsing ('Protection from X' is the Protection keyword)",
        ["CardData/Parsing/KeywordRegistry.cs"] = "the keyword's reminder text",
        ["Abilities/KeywordEnforcement.cs"] = "the keyword classifier (#3963): whether the card's protection abilities hold every printed quality, for display and deck coverage only",
    };

    [Fact]
    public void ProtectionIsRead_OnlyByTheOnePredicate()
    {
        var root = CoreRoot();
        var readers = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith("obj/", StringComparison.Ordinal) || rel.StartsWith("bin/", StringComparison.Ordinal)) continue;
            var code = ProtectionGrantedAsData.Replace(StripComments(File.ReadAllText(file)), string.Empty);
            if (ProtectionRead.IsMatch(code)) readers.Add(rel);
        }
        readers.Except(MayReadProtection.Keys).Should().BeEmpty(
            "targeting, blocking, attachment and damage ask Protection.IsProtectedFrom; nothing else reads protection (CR 702.16, #3892)");
        MayReadProtection.Keys.Except(readers).Should().BeEmpty("the list is exact: remove a file that no longer reads");
    }

    private static string StripComments(string code) =>
        Regex.Replace(Regex.Replace(code, @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\n]*", "");

    private static readonly Regex Literal = new(@"new (?:Majik\.Core\.)?(?:Abilities\.)?ProtectionAbility\(\s*""([^""]+)""", RegexOptions.Compiled);

    [Fact]
    public void EveryLiteralQuality_AFactoryGrants_IsAQualityTheModelReads()
    {
        var unread = new List<string>();
        foreach (var (names, code) in FactorySources(includeBinders: true))
        {
            if (names.Any(HandWiredPrinted.ContainsKey)) continue; // listed above

            foreach (Match m in Literal.Matches(code))
                if (ProtectionQuality.Parse(m.Groups[1].Value).Any(q => !q.IsKnown))
                    unread.Add(m.Groups[1].Value);
        }
        unread.Should().BeEmpty("a granted protection names a quality ProtectionQuality reads");
    }

    [Theory]
    [InlineData("from Humans", "OfSubtype")]
    [InlineData("from Demons and from Dragons", "OfSubtype,OfSubtype")]
    [InlineData("from black and from red", "OfColor,OfColor")]
    [InlineData("from red, from white, and from blue", "OfColor,OfColor,OfColor")]
    [InlineData("from multicolored", "Multicolored")]
    [InlineData("from monocolored", "Monocolored")]
    [InlineData("from everything", "Everything")]
    [InlineData("from all colors", "AnyColor")]
    [InlineData("from artifacts", "OfCardType")]
    [InlineData("from instants", "OfCardType")]
    [InlineData("from mana value 3 or greater", "ManaValueAtLeast")]
    [InlineData("from non-Spirit creatures", "CreaturesWithoutSubtype")]
    [InlineData("from snow", "OfSupertype")]
    [InlineData("from Elves", "OfSubtype")]
    [InlineData("from spells that are one or more colors", "SpellsOnly")]
    public void Parse_ReadsEachQuality(string text, string kinds)
    {
        string.Join(",", ProtectionQuality.Parse(text).Select(q => q.GetType().Name)).Should().Be(kinds);
    }

    private static IEnumerable<(IReadOnlyList<string> Names, string Code)> FactorySources(bool includeBinders = false)
    {
        var root = CoreRoot();
        var dirs = new List<string> { Path.Combine(root, "CardData", "Factories") };
        if (includeBinders) dirs.Add(Path.Combine(root, "CardData"));
        foreach (var dir in dirs)
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", includeBinders && dir.EndsWith("CardData") ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories))
        {
            var code = File.ReadAllText(file);
            var names = Regex.Matches(code, @"\[CardName\(""([^""]+)""\)\]").Select(m => m.Groups[1].Value).ToList();
            yield return (names, code);
        }
    }

    private static string CoreRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.Core.Tests.csproj"))) dir = dir.Parent;
        return Path.Combine(Directory.GetParent(dir!.FullName)!.FullName, "Majik.Core");
    }
}
