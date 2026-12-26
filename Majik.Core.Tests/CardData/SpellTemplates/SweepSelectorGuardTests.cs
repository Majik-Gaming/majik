using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Definitions;
using Majik.Core.CardData.SpellTemplates;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.SpellTemplates;

/// <summary>
/// #4005 guard: spell templates choose the permanents of an "all" / "each"
/// effect through the one selector (<see cref="EveryBattlefield"/> and
/// <see cref="SweepDescription"/>). A template that walks one player's
/// battlefield itself is how board wipes came to hit only their caster's
/// permanents. The walks that remain are each listed here with the text they
/// serve: "you control" / "target player controls" effects, a per-player
/// sacrifice, and walks over every player that predate the selector. The
/// list is shrink-only.
/// </summary>
[Trait("Category", "Guard")]
public class SweepSelectorGuardTests
{
    private static readonly Regex OnePlayersBattlefield = new(
        @"\b[\w.]+\.Zones\.Battlefield\.GetCards\(\)", RegexOptions.Compiled);

    /// <summary>"file: trimmed line" -> the text it serves.</summary>
    private static readonly IReadOnlyDictionary<string, string> Allowed =
        ExceptionList.Texts("Majik.Core.Tests/CardData/SpellTemplates/one-player-walks.tsv");

    [Fact]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_ONE_PLAYER_WALKS")]
    public void SpellTemplates_WalkOnePlayersBattlefield_OnlyWhereTheTextNamesThatPlayer()
    {
        var root = Path.Combine(RepoRoot(), "Majik.Core", "CardData", "SpellTemplates");
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel == "EveryBattlefield.cs") continue; // the selector itself
            foreach (var line in File.ReadLines(file))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
                if (OnePlayersBattlefield.IsMatch(trimmed)) found.Add($"{rel}: {trimmed}");
            }
        }

        found.Except(Allowed.Keys).Should().BeEmpty(
            "an all/each effect selects through EveryBattlefield and SweepDescription (#4005); list a new one-player walk only with the text that limits it to that player");
        if (Environment.GetEnvironmentVariable("MAJIK_UPDATE_ONE_PLAYER_WALKS") == "1")
            Ratchet.Prune("Majik.Core.Tests/CardData/SpellTemplates/one-player-walks.tsv", row => !found.Contains(row[0]));
    }

    [Theory]
    [InlineData("creatures")]
    [InlineData("non-Pirate creature")]
    [InlineData("Dragon creatures")]
    [InlineData("non-Dragon creatures")]
    [InlineData("creature without flying")]
    [InlineData("creatures that entered this turn")]
    [InlineData("creatures [with mana value 2 or less]")]
    [InlineData("creature your opponents control")]
    [InlineData("attacking creatures")]
    [InlineData("tapped creatures")]
    [InlineData("untapped creatures")]
    [InlineData("creature except for creatures you control with flying")]
    public void SweepDescription_ReadsEveryDescriptionAnImplementedSweeperPrints(string text) =>
        SweepDescription.Parse(text).Should().NotBeNull();

    [Theory]
    [InlineData("other creatures")]
    [InlineData("creature with power 4 or greater")]
    [InlineData("white and/or blue creature")]
    public void SweepDescription_DoesNotGuessAtWordsItCannotRead(string text) =>
        SweepDescription.Parse(text).Should().BeNull("a sweep it cannot read is not bound rather than choosing other creatures");

    [Theory]
    [InlineData("artifacts")]
    [InlineData("artifacts with mana value 3 or less")]
    [InlineData("nonland permanents")]
    [InlineData("nonland permanents your opponents control")]
    [InlineData("artifacts and enchantments")]
    [InlineData("artifacts, creatures, and lands")]
    [InlineData("enchantments you don't control")]
    [InlineData("permanents except for artifacts and lands")]
    [InlineData("creatures and planeswalkers")]
    public void SweepDescription_ReadsThePermanentDescriptionsSweepersPrint(string text) =>
        SweepDescription.ParsePermanents(text).Should().NotBeNull();

    [Theory]
    [InlineData("artifacts named Wirefly")]
    [InlineData("permanents of the chosen type")]
    [InlineData("lands target player controls")]
    [InlineData("permanents other than this Equipment")]
    [InlineData("nonland permanents with mana value X or less")]
    [InlineData("artifacts, then ~ deals damage to each creature")]
    [InlineData("permanents at the beginning of the next end step")]
    public void SweepDescription_DoesNotDropWordsAfterAPermanentKind(string text) =>
        SweepDescription.ParsePermanents(text).Should().BeNull("a word after the kind it cannot read is not dropped");

    [Theory]
    [InlineData("artifacts")]
    [InlineData("artifacts and creatures")]
    [InlineData("creatures and planeswalkers")]
    public void SweepDescription_ACreatureSweepDoesNotReadOtherKinds(string text) =>
        SweepDescription.Parse(text).Should().BeNull("a creature sweep reads creatures only; the permanent sweep reads the rest");

    [Theory]
    [InlineData("player", false, DamagedPlayers.Each)]
    [InlineData("opponent", false, DamagedPlayers.Opponents)]
    [InlineData("planeswalker", true, DamagedPlayers.None)]
    public void SweepDescription_ReadsTheSecondHalfOfADamageSweep(string also, bool planeswalkers, DamagedPlayers players)
    {
        var read = SweepDescription.Every.WithAlso(also);
        read.Should().NotBeNull();
        read!.AlsoPlaneswalkers.Should().Be(planeswalkers);
        read.AlsoPlayers.Should().Be(players);
    }

    [Theory]
    [InlineData("creature you control")]
    [InlineData("non-Bolas planeswalker")]
    [InlineData("player instead")]
    public void SweepDescription_DoesNotDropASecondHalfItCannotRead(string also) =>
        SweepDescription.Every.WithAlso(also).Should().BeNull();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test output");
    }
}
