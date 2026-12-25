using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The definition form of a whole-line "When this [permanent] enters, scry N." (CR 603.6a, 701.22, 701.25): the
/// shared triggered frame, which the triggered family alone writes.</summary>
[Trait("Category", "Guard")]
public sealed class LibraryLookTriggerDefinitionTests
{
    [Theory]
    [InlineData("When this creature enters, scry 2.", "Creature", LibraryOperation.Scry, 2)]
    [InlineData("When this land enters, surveil 1.", "Land", LibraryOperation.Surveil, 1)]
    [InlineData("When this creature dies, scry 1.", "Creature", LibraryOperation.Scry, 1)]
    [InlineData("When this creature enters or dies, surveil 2.", "Creature", LibraryOperation.Surveil, 2)]
    public void TheWholeLineFamilyDefinesTheSharedFrameAndOneWriterClaimsIt(
        string line, string type, LibraryOperation operation, int count)
    {
        var card = new CardEntity { Name = "Fixture Looker", TypeLine = type, OracleText = line };
        WholeLineFamily family = operation == LibraryOperation.Scry ? new ScryFamily() : new SurveilFamily();
        var reading = family.Read(card, line);

        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading!)!));

        Assert.Equal(new EffectDef.LibraryLook(operation, QuantityDef.Of(count)), frame.Effect);
        Assert.Contains("LibraryLook", AbilitySource.Write(card.Name, 0, frame, AbilitySource.Writers).Call);
        Assert.Equal(line, Grammar.Engine.Start(card).Render(NodeKind.Ability, frame));
    }
}
