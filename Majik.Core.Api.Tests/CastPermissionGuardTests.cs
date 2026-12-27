using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5142 — where a spell may be cast from is judged in one place
/// (<c>CastFrom</c>, at CR 601.2a). Another way into the cast steps, or another
/// cast that skips the judge, would be a second path with its own rules.
/// </summary>
[Trait("Category", "Guard")]
public sealed class CastPermissionGuardTests
{
    [Fact]
    public void OnlyThe601_2aStage_AsksWhereACardMayBeCastFrom() =>
        Uses(@"\bCastFrom\.WhyNot\(").Should().Equal("Majik.Core/Game/Casting/ProposeTheSpell.cs");

    [Fact]
    public void OnlyTheCastFlow_RunsTheCastSteps() =>
        Uses(@"\bCastPipeline\.RunAsync\(").Should().Equal("Majik.Core/Game/SpellCastFlow.cs");

    [Fact]
    public void OnlyTheDriver_CastsASpell() =>
        Uses(@"\.CastAsync\(").Should().Equal("Majik.Core/Game/TurnDriver.cs");

    // A cast made while an effect resolves is not a cast made with priority, so CastFrom leaves it to the effect that makes
    // it (CR 608.2g). The effect says so explicitly (EffectCast), and it is never inferred from how the cast is paid. Each
    // type that makes one declares it. The player's own proposed cast never does.
    private static bool IsResolvingCastUse(MemberAccessExpressionSyntax access)
    {
        var receiver = access.Expression switch
        {
            SimpleNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax qualified => qualified.Name.Identifier.ValueText,
            _ => null,
        };
        return receiver == "EffectCast"
            || receiver == "FreeCast" && access.Name.Identifier.ValueText is "Unrestricted" or "MayCastOneAsync"
            || receiver == "CardCopies" && access.Name.Identifier.ValueText == "MayCastCopyAsync";
    }

    [Fact]
    public void OnlyTheListedEffects_CastWithoutPriority()
    {
        var root = RepoRoot();
        var issues = new List<string>();
        foreach (var path in SourceFiles(root))
        {
            var source = File.ReadAllText(path);
            if (!source.Contains("EffectCast", StringComparison.Ordinal)
                && !source.Contains("FreeCast", StringComparison.Ordinal)
                && !source.Contains("CardCopies", StringComparison.Ordinal)
                && !source.Contains("CastsWhileResolving", StringComparison.Ordinal)) continue;

            var file = Path.GetRelativePath(root, path).Replace('\\', '/');
            var syntax = CSharpSyntaxTree.ParseText(source).GetRoot();
            var uses = syntax.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Where(access => IsResolvingCastUse(access))
                .ToLookup(access => access.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault());
            foreach (var type in syntax.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var declares = type.AttributeLists.SelectMany(list => list.Attributes)
                    .Any(attr => attr.Name.ToString() is "CastsWhileResolving" or "CastsWhileResolvingAttribute");
                // The bot only asks whether the copy could be cast.
                var casts = uses[type].Any(access => !(file == "Majik.Core/Players/Agents/CastJudge.cs"
                    && type.Identifier.ValueText == "CastJudge" && access.Name.Identifier.ValueText == "PayingItsCosts"));
                if (casts && !declares)
                    issues.Add($"{file}: {type.Identifier} uses a resolving-cast permission and needs [CastsWhileResolving] (CR 608.2g).");
                if (declares && !casts)
                    issues.Add($"{file}: remove [CastsWhileResolving] from {type.Identifier} or restore its resolving-cast use.");
            }
            if (uses[null].Any()) issues.Add($"{file}: put the resolving-cast use on a type declared with [CastsWhileResolving].");
        }
        Assert.True(issues.Count == 0, string.Join(Environment.NewLine, issues));

        var driver = File.ReadAllText(Path.Combine(root, "Majik.Core", "Game", "TurnDriver.cs"));
        Regex.Matches(driver, @"\.CastAsync\(").Should().HaveCount(1);
        Regex.Matches(driver, @"\bEffectCast\.").Should().BeEmpty();
        var judge = File.ReadAllText(Path.Combine(root, "Majik.Core", "Players", "Agents", "CastJudge.cs"));
        Regex.Matches(judge, @"\.CastAsync\(|(?<!WhyNot)(?:Cast|PlayLand)WhileResolving|\bResolvingCastOffer\b").Should().BeEmpty("it only asks");
    }

    /// <summary>#5147 — which costs a cast may be announced with is judged in
    /// one place (<c>CastCosts</c>, at CR 601.2b), and the costs a proposal
    /// carries reach the cast only through it.</summary>
    [Fact]
    public void OnlyThe601_2bStage_TakesTheProposedCostsIntoACast()
    {
        Uses(@"\bCastCosts\.WhyNot\(").Should().Equal("Majik.Core/Game/Casting/AnnounceChoices.cs");
        // The pipeline only sets aside an earlier cast's "A or B" answers.
        Uses(@"\bproposal\.Offered\b").Should().Equal(
            "Majik.Core/Game/Casting/CastCosts.cs", "Majik.Core/Game/Casting/CastPipeline.cs");
    }

    /// <summary>CR 702.34a — a cost a way of casting requires is added by the
    /// stage, so a cast proposed without the offer pays it too.</summary>
    [Fact]
    public void TheOffer_BuildsNoRequiredCost() =>
        File.ReadAllText(Path.Combine(RepoRoot(), "Majik.Core", "Game", "Offering", "CastOptions.cs"))
            .Should().NotMatchRegex(@"new \w*(AdditionalCost|BasicLandCost)\(");

    /// <summary>#5246: a permission that names no price casts the card as from
    /// the hand (CR 118.9a), so a cost the cast options offer for that cast
    /// must not test the zone itself: <c>CastFrom</c> is the one judge of it
    /// (CR 601.3). The costs that do read it (as <c>card.Zone</c> or as the
    /// hand holding the card) are pinned here, each because its rules text ties
    /// it to a zone (flashback, escape, madness, the exile and graveyard
    /// permissions, miracle, fuse, suspend, the graveyard blitz of Tenacious
    /// Underdog) or because no cast option offers it outside the hand yet
    /// (#5282). An adventure (CR 716.3), a split card's half (CR 709.3) and a
    /// blitz cast from the hand are not zone-bound: each is cast from any zone
    /// its card may be (#5284), and a fused cast is kept to the hand by
    /// <c>CastFrom</c> (CR 702.102a). A cost added to this list must be one
    /// of those; evoke, spectacle, pitch and a printed alternative never are.</summary>
    [Fact]
    public void AnAlternativeCost_AsksItsCastZone_OnlyWhereItsRulesTieItToOne() =>
        Uses(@"\bcard\??\.Zone\b|\.Hand\.(ContainsCard|GetCards\(\)\.Contains)\(card\)")
            .Where(f => f.StartsWith("Majik.Core/Costs/") && f is not
                ("Majik.Core/Costs/ObjectCostSelection.cs" or "Majik.Core/Costs/PaidObjectCost.cs"))
            .Should().Equal(
            "Majik.Core/Costs/BlitzAlternativeCost.cs",
            "Majik.Core/Costs/CastFromExileAlternativeCost.cs",
            "Majik.Core/Costs/ConvokeAlternativeCost.cs",
            "Majik.Core/Costs/DelveAlternativeCost.cs",
            "Majik.Core/Costs/EscapeAlternativeCost.cs",
            "Majik.Core/Costs/ExileCastAlternativeCost.cs",
            "Majik.Core/Costs/FlashAlternativeCost.cs",
            "Majik.Core/Costs/FlashbackAlternativeCost.cs",
            "Majik.Core/Costs/FuseAlternativeCost.cs",
            "Majik.Core/Costs/GraveyardCastAlternativeCost.cs",
            "Majik.Core/Costs/GraveyardNonOwnerCastAlternativeCost.cs",
            "Majik.Core/Costs/HarmonizeAlternativeCost.cs",
            "Majik.Core/Costs/MadnessAlternativeCost.cs",
            "Majik.Core/Costs/MiracleAlternativeCost.cs",
            "Majik.Core/Costs/OverloadAlternativeCost.cs",
            "Majik.Core/Costs/PayManaIfThirteenCreaturesAlternativeCost.cs",
            "Majik.Core/Costs/SurgeAlternativeCost.cs",
            "Majik.Core/Costs/SuspendAlternativeCost.cs");

    private const string PricedFromTheManaValue =
        @"\b(GrantRuntimeExileCast|GrantMadnessCast|ExilePlayPermission\.Grant(Until)?"
        + @"|GrantRuntimeFlashback|GrantRuntimeEscape|GrantRuntimeGraveyard(NonOwner)?Cast)\s*\([^;{=]*\bManaCostValue\b";

    /// <summary>#5835, #5857 — CR 118.6: a card with no mana cost reads as zero
    /// from <c>ManaCostValue</c>, so a permission priced from it casts that card
    /// for nothing. A grant says a <c>PermittedCastPrice</c>, or takes no price
    /// and is judged as the card's mana cost.</summary>
    [Fact]
    public void NoPermissionIsPricedFromItsManaCostValue()
    {
        // Whole files, not lines: a call wraps.
        var root = RepoRoot();
        new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Server" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(path => Regex.IsMatch(
                string.Join('\n', File.ReadLines(path).Where(line => !line.TrimStart().StartsWith("//"))),
                PricedFromTheManaValue))
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData("card.GrantRuntimeExileCast(you, card.ManaCostValue);")]
    [InlineData("card.GrantMadnessCast(you, card.ManaCostValue);")]
    [InlineData("ExilePlayPermission.Grant(card, you, card.ManaCostValue);")]
    [InlineData("ExilePlayPermission.GrantUntil(\n    top, you, top.ManaCostValue, expiry);")]
    [InlineData("target.GrantRuntimeFlashback(target.ManaCostValue);")]
    [InlineData("card.GrantRuntimeGraveyardCast(card.ManaCostValue);")]
    [InlineData("card.GrantRuntimeGraveyardNonOwnerCast(you, card.ManaCostValue);")]
    [InlineData("card.GrantRuntimeEscape(card.ManaCostValue, 3);")]
    public void SuchAPrice_IsWhatTheGuardFinds(string call) =>
        Regex.IsMatch(call, PricedFromTheManaValue).Should().BeTrue();

    /// <summary>CR 702.35a — madness's price is an alternative cost of its own,
    /// so only its triggered ability offers it.</summary>
    [Fact]
    public void OnlyTheMadnessAbility_OffersTheMadnessCost() =>
        Uses(@"EffectCast\.ForMadness\(").Should().Equal("Majik.Core/Keywords/Madness.cs");

    /// <summary>#5857 — CR 118.6: whether the cast rules can ask for a card's
    /// mana cost when it has none is <c>UnpayableCost</c>'s question, asked
    /// when a spell is proposed. An offer or a permission that skips such cards
    /// itself is a second judge of it.</summary>
    [Fact]
    public void OnlyUnpayableCost_AsksWhetherACardHasNoManaCost() =>
        Uses(AsksForNoManaCost)
            .Where(path => Regex.IsMatch(path, "^Majik[.]Core/(Costs|Game|Keywords|Players|Primitives|Rules|Services|Spells)/"))
            .Should().Equal("Majik.Core/Costs/UnpayableCost.cs");

    private const string AsksForNoManaCost =
        @"IsNullOr(Empty|WhiteSpace)\([^()]*\.ManaCost\)|\bManaCost: var \w+|\.ManaCost\.Length\b";

    [Theory]
    [InlineData("if (card is not Card concrete || string.IsNullOrWhiteSpace(concrete.ManaCost)) continue;")]
    [InlineData("&& card is Card { ManaCost: var printed }")]
    [InlineData("if (card.ManaCost.Length == 0) return false;")]
    public void SuchATest_IsWhatTheGuardFinds(string line) =>
        Regex.IsMatch(line, AsksForNoManaCost).Should().BeTrue();

    private static IEnumerable<string> Uses(string pattern)
    {
        var root = RepoRoot();
        var uses = new Regex(pattern);
        return SourceFiles(root)
            .Where(path => File.ReadLines(path).Any(line => !line.TrimStart().StartsWith("//") && uses.IsMatch(line)))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Server" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test output");
    }
}
