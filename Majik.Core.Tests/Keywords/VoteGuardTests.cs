using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Tests.Services;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Keywords;

/// <summary>
/// CR 701.38c — a vote has one procedure, <c>VoteAction</c>: nothing else marks a question as a ballot. And every pool card that
/// uses voting is listed with the slice of the voting item (Project item 348769476) that owns it, so a card added by a data
/// refresh is not missed.
/// </summary>
[Trait("Category", "Guard")]
public sealed class VoteGuardTests
{
    private const string Owner = "VoteAction.cs";

    /// <summary>Each pool card that uses voting, by the slice that implements its vote.</summary>
    private static readonly Dictionary<string, int> Inventory = new(StringComparer.Ordinal)
    {
        // Two words, an effect counted per vote.
        ["Selvala's Stampede"] = 2,
        ["Capital Punishment"] = 4,
        ["Emissary Green"] = 4,
        ["Expropriate"] = 4,
        ["Fateful Tempest"] = 4,
        ["Lieutenants of the Guard"] = 4,
        ["Messenger Jays"] = 4,
        ["Orchard Elemental"] = 4,
        ["Tivit, Seller of Secrets"] = 4,
        ["Travel Through Caradhras"] = 4,
        // Two words, the majority decides.
        ["Bite of the Black Rose"] = 5,
        ["Coercive Portal"] = 5,
        ["Galadriel, Elven-Queen"] = 5,
        ["Magister of Worth"] = 5,
        ["Path of the Animist"] = 5,
        ["Path of the Enigma"] = 5,
        ["Path of the Ghosthunter"] = 5,
        ["Path of the Pyromancer"] = 5,
        ["Path of the Schemer"] = 5,
        ["Plea for Power"] = 5,
        ["Sail into the West"] = 5,
        ["Split Decision"] = 5,
        ["Trial of a Time Lord"] = 5,
        ["Tyrant's Choice"] = 5,
        // Everything with the most votes or tied for it.
        ["Council Guardian"] = 5,
        ["Council's Judgment"] = 5,
        ["Custodi Squire"] = 5,
        // Triggers on players finishing voting.
        ["Erestor of the Council"] = 3,
        ["Grudge Keeper"] = 3,
        ["Model of Unity"] = 3,
        // Extra votes and control of votes.
        ["Ballot Broker"] = 6,
        ["The Valeyard"] = 6,
        ["Brago's Representative"] = 6,
        ["Illusion of Choice"] = 6,
        // Secret votes.
        ["Círdan the Shipwright"] = 7,
        ["Elrond of the White Council"] = 7,
        ["Mob Verdict"] = 7,
        ["Trap the Trespassers"] = 7,
        ["Truth or Consequences"] = 7,
        ["Vault 11: Voter's Dilemma"] = 7,
    };

    private static readonly Regex UsesVoting = new(@"\b(vote|votes|voted|voting)\b", RegexOptions.IgnoreCase);

    /// <summary>The places in <paramref name="source"/> that mark a question as a ballot.</summary>
    private static IEnumerable<string> Marks(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        foreach (var node in root.DescendantNodes())
        {
            if (node is ObjectCreationExpressionSyntax creation && creation.Type.ToString().EndsWith("VoteHint", StringComparison.Ordinal))
                yield return creation.ToString();
            else if (node is AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.Text: "Vote" }, Parent: InitializerExpressionSyntax } assignment)
                yield return assignment.ToString();
        }
    }

    private static List<string> FilesThatMarkABallot() =>
        new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot" }
            .SelectMany(project => Directory.EnumerateFiles(
                Path.Combine(ApnapOrderGuardTests.RepoRoot(), project), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(file => Marks(File.ReadAllText(file)).Any())
            .Select(file => Path.GetFileName(file))
            .ToList();

    [Fact]
    public void OnlyTheVoteProcedureMarksAQuestionAsABallot() =>
        FilesThatMarkABallot().Should().Equal(Owner);

    [Theory]
    [InlineData("var r = new ChoiceRequest(k, d, 1, 1, o) { Vote = new(player) };")]
    [InlineData("var h = new VoteHint(player);")]
    [InlineData("var r = request with { Vote = hint };")]
    public void TheScanSeesAQuestionMarkedElsewhere(string source) =>
        Marks($"class C {{ void M() {{ {source} }} }}").Should().NotBeEmpty();

    [Fact]
    public void EveryPoolCardThatUsesVotingIsInTheInventory()
    {
        var pool = EmbeddedCardRepository.Shared.Search(null, false, int.MaxValue)
            .Where(card => UsesVoting.IsMatch(WithoutItsName(card.Name, card.OracleText)))
            .Select(card => card.Name);

        pool.Should().BeEquivalentTo(Inventory.Keys, "each card that uses voting needs the slice that implements it");
        Inventory.Should().HaveCount(40);
    }

    private static string WithoutItsName(string name, string? text) =>
        name.Split(" // ").Append(name).OrderByDescending(part => part.Length)
            .Aggregate(text ?? string.Empty, (rest, part) => rest.Replace(part, "~", StringComparison.Ordinal));
}
