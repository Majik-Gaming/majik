using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The joined activation turns a line down on the words its rows declare
/// (<c>TriggerInstructionRow.JoinedWords</c>). A wording a row reads and does not declare is named here.</summary>
[Trait("Category", "Guard")]
public sealed class JoinedActivationWordsGuardTests
{
    [Fact]
    public void EveryRowOfAJoinedActivationDeclaresItsWords() =>
        Assert.Empty(InstructionRows.All.Where(row => (row.JoinedHosts & InstructionHost.Activation) != 0 && row.JoinedWords.Count == 0)
            .Select(row => row.Id));

    [Fact]
    public void TheWordsHideNoPoolLine()
    {
        var family = new JoinedActivationFamily();
        var everyJoin = new JoinedActivationFamily(asksEveryJoin: true);
        var hidden = new List<string>();
        var read = 0;
        foreach (var card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            using var cache = LineReadingCache.Enter();
            foreach (var line in PrintedLines.Of(card))
            {
                if (everyJoin.Read(card, line) is not { } reading) continue;
                read++;
                if (family.Read(card, line) != reading) hidden.Add($"{card.Name}: {line.RecordText}");
            }
        }
        Assert.True(read > 0, "No pool line was read.");
        Assert.True(hidden.Count == 0, "JoinedWords hides these lines:\n" + string.Join("\n", hidden.Take(20)));
    }

    // The life of a named player is a step only when its row declares the words and a game plays it.
    [Theory]
    [InlineData("Each player loses 1 life. You gain 1 life.")]
    [InlineData("You gain 1 life. Each player loses 1 life.")]
    [InlineData("Each player gains 1 life. Draw a card.")]
    [InlineData("Target player gains 3 life and draws a card.")]
    [InlineData("You draw a card and target opponent gains 3 life.")]
    public void ALineWithAnUnprovedLifeStepIsRefusedWhole(string instruction)
    {
        var line = "{T}: " + instruction;
        var card = new CardEntity { Name = "Fixture", TypeLine = "Artifact", OracleText = line };
        Assert.Null(new JoinedActivationFamily().Read(card, line));
        Assert.Null(new JoinedActivationFamily(asksEveryJoin: true).Read(card, line));
    }

    [Theory]
    [InlineData("Draw a card, then discard a card", true)]
    [InlineData("This creature deals 1 damage to any target and you gain 1 life", true)]
    [InlineData("You gain 1 life. Then scry 1", true)]
    [InlineData("Draw a card", false)]
    [InlineData("Untap target creature, then draw a card", false)]
    [InlineData("Draw a card, then target creature gets +1/+1 until end of turn", true)]
    [InlineData("Draw a card, then seek a card", false)]
    [InlineData("Draw a card, then discard a card. Untap this creature", false)]
    [InlineData("Put a +1/+1 counter on target artifact, creature, or land", false)]
    [InlineData("", false)]
    [InlineData("Draw a card. ", false)]
    public void TheWordsOfAStepFollowEachSentence(string instruction, bool may) =>
        Assert.Equal(may, JoinedInstructionSteps.MayJoin(instruction));
}
