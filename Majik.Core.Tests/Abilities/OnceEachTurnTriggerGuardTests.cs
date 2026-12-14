using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>
/// #5770 — what a card may only do so often in a turn is counted on the object
/// (<see cref="TriggeredAbility.OnceEachTurnLine"/>, and a
/// <see cref="TurnFlag"/> read against the turn), so no card needs to hear a
/// turn begin to clear a counter of its own. Such a counter belongs to the
/// build, not the object: a copy of the game shares it, a new object keeps it,
/// and an ability given to another card does not take it.
/// </summary>
[Trait("Category", "Guard")]
public sealed class OnceEachTurnTriggerGuardTests
{
    private const string CardData = "Majik.Core/CardData";

    // A line of the card itself: an ability it grants in quotes is another's.
    private static readonly Regex Limited = new(
        "^[^\"]*\\bThis ability triggers only once each turn\\b", RegexOptions.CultureInvariant);

    private static readonly Regex Reminder = new(@"\s*\([^()]*\)", RegexOptions.CultureInvariant);

    [Fact]
    public void NoNewCardBuildListensForATurnToBegin()
    {
        Ratchet.Rises("card-turn-resets", TurnStartReads).Should().BeEmpty(
            "a card resets nothing by hand: a once-a-turn trigger is TriggeredAbility.OnceEachTurnLine, "
            + "a turn flag is CardBuildContext.FlagForThisTurn (CR 400.7, 500.1)");
    }

    [Fact]
    public void TheCountRejectsAnAddedSubscription_AndNotAMentionInACommentOrAString()
    {
        const string file = CardData + "/Factories/ZzFactory.cs";
        var mention = new Source(file,
            "/// <see cref=\"TurnStartedEvent\"/>\nclass Zz { string S = \"TurnStartedEvent\"; /* TurnStartedEvent */ }");
        var subscription = new Source(file,
            "class Zz { void Wire(IEventBus bus) => bus.Subscribe<TurnStartedEvent>(_ => { }); }");

        TurnStartReads(mention).Should().BeEmpty();
        Ratchet.Compare("card-turn-resets", TurnStartReads(subscription), TurnStartReads(mention), [])
            .Should().ContainSingle().Which.Should().Contain("ZzFactory.cs");
    }

    [Fact]
    public void EveryFactoryCard_PutsItsOnceEachTurnTriggerOnTheMechanism()
    {
        var cards = EmbeddedCardRepository.Shared
            .Search(q: null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => LimitedLines(row) > 0 && ImplementedCardNames.FactoryBackedNames.Contains(row.Name))
            .OrderBy(row => row.Name, StringComparer.Ordinal)
            .ToList();
        cards.Select(c => c.Name).Should().Contain(
            ["Hostile Investigator", "Tameshi, Reality Architect"], "the guard reads the cards it was written for");

        var missing = new List<string>();
        foreach (var row in cards)
        {
            using var game = new TestGame();
            var card = (Card)game.Place(game.Alice, row.Name, ZoneType.Hand);
            var limited = card.AbilitiesOfEveryFace.OfType<TriggeredAbility>()
                .Select(a => a.OnceEachTurnLine).OfType<string>().Distinct().Count();
            if (limited < LimitedLines(row)) missing.Add(row.Name);
        }

        missing.Should().BeEmpty(
            "\"this ability triggers only once each turn\" is TriggeredAbility.OnceEachTurnLine, "
            + "never a flag, counter or event handler of the card's own");
    }

    private static int LimitedLines(CardEntity row) =>
        (row.OracleText ?? "").Split('\n').Count(line => Limited.IsMatch(Reminder.Replace(line, "").Trim()));

    /// <summary>How often each file under the card data names
    /// <see cref="TurnStartedEvent"/> in code.</summary>
    private static IReadOnlyDictionary<string, int> TurnStartReads(Ratchet.ITree tree) =>
        tree.FilesContaining(CardData, ".cs", nameof(TurnStartedEvent))
            .Select(path => (path, Count: CSharpSyntaxTree.ParseText(tree.Read(path)!).GetRoot().DescendantNodes()
                .OfType<IdentifierNameSyntax>().Count(n => n.Identifier.ValueText == nameof(TurnStartedEvent))))
            .Where(file => file.Count > 0)
            .ToDictionary(file => file.path, file => file.Count, StringComparer.Ordinal);

    /// <summary>A tree of one file.</summary>
    private sealed class Source(string path, string code) : Ratchet.ITree
    {
        public string? Read(string file) => file == path ? code : null;
        public byte[] ReadBytes(string file) => Encoding.UTF8.GetBytes(Read(file)!);
        public IReadOnlyList<string> Files(string folder) => [path];
    }
}
