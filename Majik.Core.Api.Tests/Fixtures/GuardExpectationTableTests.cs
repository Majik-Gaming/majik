using Majik.Core.CardData;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class GuardExpectationTableTests
{
    [Theory]
    [InlineData("tap.activated\tCard")]
    [InlineData("tap.activated\tCard\t[")]
    [InlineData("tap.activated\tCard\tnull\t")]
    [InlineData("tap.activated\tCard\tnull\twhy\textra")]
    [InlineData("tap.activated\tCard\tnull\ntap.activated\tCard\tnull")]
    public void MalformedOrDuplicateRowsFail(string text) =>
        Assert.Throws<InvalidOperationException>(() => GuardExpectations.Read(text));

    [Theory]
    [InlineData("Shared Discovery", 1, 0)]
    [InlineData("Group Project", 0, 1)]
    public void ThePrintedSpellNeedsItsOwnTypedTapCost(string name, int required, int flashback)
    {
        var definition = NamedCardFactory.RequireDefinition(name);
        var face = Assert.Single(definition.Faces);
        Assert.True(TapCostClassGuardTests.HasSpellTapCost(name, definition, required, flashback));
        Assert.False(TapCostClassGuardTests.HasSpellTapCost(name, definition, flashback, required));

        var withoutCost = new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, spell: face.Spell)));
        Assert.False(TapCostClassGuardTests.HasSpellTapCost(name, withoutCost, required, flashback));
    }
}
