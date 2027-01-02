using Majik.Core.Definitions.Storage;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class CountedTokenBatchReaderTests
{
    [Theory]
    [InlineData("For each land you control, create a Treasure token.")]
    [InlineData("Create a 1/1 green Elf Warrior creature token for each Elf you control.")]
    [InlineData("Create a number of 2/2 white Cat creature tokens equal to the number of creatures you control.")]
    [InlineData("Create X tapped 2/2 black Zombie creature tokens, where X is the number of instant and sorcery cards in your graveyard.")]
    [InlineData("Converge — Create a 1/1 white Kor Ally creature token for each color of mana spent to cast this spell.")]
    public void TheWordingSurvivesStorageForANewName(string words)
    {
        var row = WriterTestKit.Row("Fixture counted batch", "Sorcery", text: words, power: null, toughness: null);
        var generated = WriterTestKit.Written(row);
        Assert.Equal(generated.Definition, DefinitionText.Read(
            DefinitionText.Write(generated.ClassName, generated.Definition), generated.ClassName, row.Name));
    }

    [Theory]
    [InlineData("Sorcery", "For each land it controls, create a Treasure token.")]
    [InlineData("Sorcery", "Create tenth Treasure tokens for each land you control.")]
    [InlineData("Sorcery", "Create a Treasure token for each land you control unless it is a Forest.")]
    [InlineData("Sorcery", "Create X 2/2 white Cat creature tokens, where X is that much.")]
    [InlineData("Creature — Bird", "When this creature enters, create a Treasure token for each color of mana spent to cast this spell.")]
    public void AChangedRoleAmountRiderOrHostIsRefused(string type, string words)
    {
        var body = type == "Sorcery" ? null : "2";
        var row = WriterTestKit.Row("Fixture counted batch", type, text: words, power: body, toughness: body);
        Assert.Contains(WriterTestKit.Refused(row), refusal => refusal.Contains("read", StringComparison.OrdinalIgnoreCase));
    }
}
