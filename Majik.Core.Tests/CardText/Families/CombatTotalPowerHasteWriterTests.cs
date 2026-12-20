using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one trigger proof partition")]
public sealed class CombatTotalPowerHasteWriterTests
{
    [Theory]
    [InlineData("reveal cards from the top of your library until you reveal a land card. Put that card onto the battlefield tapped and the rest on the bottom of your library in a random order.")]
    [InlineData("draw a card.")]
    public void TheCombatPowerConditionDoesNotClaimAnUnprovedEffect(string effect)
    {
        var line = "At the beginning of combat on your turn, if creatures you control have total power 8 or greater, " + effect;
        var row = new CardEntity
        {
            Name = "Fixture",
            ManaCost = "{2}{G}",
            TypeLine = "Creature — Frog Scout",
            Power = "1",
            Toughness = "2",
            OracleText = line,
        };
        var family = new TriggeredLineFamily();
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _);
        Assert.NotNull(frame);
        Assert.Null(family.Read(row, line));
        Assert.False(OracleTriggeredAbilityBinder.InstallsFrame(row, line));
        Assert.Null(((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name));
        Assert.Null(DefinitionGenerator.Generate(row).Card);
    }
}
