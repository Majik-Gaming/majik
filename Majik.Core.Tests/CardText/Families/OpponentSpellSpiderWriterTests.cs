using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one trigger proof partition")]
public sealed class OpponentSpellSpiderWriterTests
{
    [Theory]
    [InlineData("Whenever an opponent casts an instant or sorcery spell, reveal cards from the top of your library until you reveal a land card. Put that card onto the battlefield tapped and the rest on the bottom of your library in a random order.")]
    [InlineData("Whenever an opponent casts an instant or sorcery spell, put a -1/-1 counter on this creature.")]
    public void AnInstantOrSorceryTriggerDoesNotClaimAnUnprovedEffect(string line)
    {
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
