using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>CR 601.2g, 605.3b. A condition on an ability says what a payment can change. The payment search
/// takes one that says nothing as changeable by every step, and then runs into its limit on a board with many sources.</summary>
[Trait("Category", "Guard")]
public sealed class ManaPaymentConditionGuardTests
{
    // Each of these reads only characteristics, zones or attachment, which the search follows by themselves, or a
    // fact no cost and no mana ability changes: speed (CR 702.179a,d), combat, the turn, a designation, a choice made.
    private static readonly string[] NothingAPaymentCountsChanges =
    [
        "AnyObject", "HasCardType", "HasChosenCreatureType", "HasChosenColor", "IsSuspected", "HasCardSubtype",
        "IsHistoricObject", "HasCardSupertype", "HasColor", "WithKeyword", "PermanentManaValue", "CardManaValue",
        "ColorsCounted", "PowerCompared", "ToughnessCompared", "PowerEqualsToughness", "LowerPowerThanSource",
        "HigherPowerThanSource", "ControlledByYou", "ControlledByAnOpponent", "NotTheSource", "IsAToken", "IsTransformed",
        "IsMonstrous", "EnteredThisTurn", "IsAttackingNow", "Blocking", "IsAttackingAlone", "BlocksSource", "IsCommander",
        "IsBlockedNow", "HasName", "SharesTheSourcesName", "ExactPt", "InYourTurn", "InAnotherTurn",
        "NoSpellCastByYouThisTurn", "NonlandEntriesForYou", "OwnedByTheController", "IsTheAttachedHost",
        "SharesTypeWithHost", "SourceIsAttached", "YouControlTotalPowerAtLeast", "YouHavePoison", "YouHoldTheBlessing",
        "YouHoldTheCrown", "IsAttachedToTheSource", "DevotionBelow", "YouCompletedDungeon", "YouHoldInitiative", "PricePaidWas",
    ];

    [Fact]
    public void EveryConditionSaysWhatAPaymentCanChange()
    {
        var source = File.ReadAllText(Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "Abilities", "ManaRead.cs"));
        var start = source.IndexOf("PaymentReadInputs InputsOf(ObjectFilter filter)", StringComparison.Ordinal);
        var arms = source[start..source.IndexOf("};", start, StringComparison.Ordinal)];
        var declared = Regex.Matches(arms, @"ObjectFilter\.(\w+)").Select(match => match.Groups[1].Value).ToHashSet();

        typeof(ObjectFilter).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(ObjectFilter)) && !type.IsSubclassOf(typeof(ObjectFilter.LiveOnly)))
            .Select(type => type.Name).Where(name => !declared.Contains(name)).Should().BeEquivalentTo(NothingAPaymentCountsChanges,
                "ManaRead.InputsOf takes a filter it does not name as fixed: add an arm there if a payment can change what a new one reads, or its name here");
    }

    // A live callback says nothing about what it reads, so the search has to take it as changeable. The one in
    // ConditionalSelfGrant is for a grant without a filter, which no AbilityCondition can make: its filter is required.
    [Fact]
    public void NoGrantInTheEngineHasOnlyALiveCallback()
    {
        var root = Ratchet.RepoRoot();
        var callbacks = Directory.EnumerateFiles(Path.Combine(root, "Majik.Core"), "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: Path.GetRelativePath(root, file).Replace('\\', '/'), Text: File.ReadAllText(file)))
            .Where(code => !code.File.Contains("/obj/") && !code.File.Contains("/bin/"))
            .SelectMany(code => Regex.Matches(code.Text, @"\bonlyWhile\s*:|new AbilityGrant\([^;]*?\bWhile = [^,]+|new (?:Effects\.)?ConditionalSelfGrant\(")
                .Select(match => $"{code.File}: {Regex.Match(match.Value, @"onlyWhile|While = .+|new \S+$").Value}"));
        callbacks.Should().BeEquivalentTo(
            "Majik.Core/Effects/AbilityEffects.cs: While = onlyWhile",
            "Majik.Core/Effects/ConditionalSelfGrant.cs: While = ConditionFilter is null ? condition : null");
    }
}
