using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackLookCastInAGameTests
{
    [Fact]
    public void ThePrintedAttackLineGenerates()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Velomachus Lorehold")!;
        var result = DefinitionGenerator.Generate(card);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
    }

    [Theory]
    [InlineData("seven", "X")]
    [InlineData("your library", "their library")]
    [InlineData("look at", "reveal")]
    [InlineData("instant or sorcery", "nonland")]
    [InlineData("less than or equal to", "less than")]
    [InlineData("this creature's", "target creature's")]
    [InlineData("in a random order", "in any order")]
    [InlineData("bottom", "top")]
    public void ChangedInstructionsAreUnread(string oldWords, string newWords)
    {
        var changed = AttackLookCastInstructionGame.Example.Replace(oldWords, newWords, StringComparison.Ordinal);
        Assert.False(TriggerProductGame.Allowed("Whenever this creature attacks", changed));
    }
}
