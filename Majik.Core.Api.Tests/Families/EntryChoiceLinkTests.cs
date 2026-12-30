using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class EntryChoiceLinkTests
{
    // CR 607.2d. Static groups need their own choice just as a mana or cost ability does.
    [Theory]
    [InlineData("Plague Engineer")]
    [InlineData("Caged Sun")]
    public void StaticGroupRequiresExactlyOneMatchingChoice(string name)
    {
        var face = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!).Card!.Definition.Faces[0];
        var setter = Assert.Single(face.Abilities.OfType<AsEntersChoiceDef>());
        var group = Assert.Single(face.Abilities.OfType<AbilityDef.Static>());
        FaceDef Face(params AbilityDef[] abilities) => new(face.Printed, new Seq<AbilityDef>(abilities));

        Assert.Throws<ArgumentException>(() => Face(group));
        Assert.Throws<ArgumentException>(() => Face(setter, setter, group));
        var wrong = setter.Slot == ChoiceSlot.Color ? new AsEntersChoiceDef() : AsEntersChoiceDef.OfColor();
        Assert.Throws<ArgumentException>(() => Face(wrong, group));
        _ = Face(setter, group);
    }
}
