using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.TestSupport;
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

    [Fact]
    public void LaterTapBoardSelectsItsPrintedAbilityEvenWithOtherTapCosts()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Crookclaw Elder");
        var abilities = source.Abilities.OfType<ActivatedAbility>().Reverse().ToArray();

        const string wizardLine = "Tap two untapped Wizards you control: Target creature gains flying until end of turn";
        var chosen = Assert.Single(TapCostClassGuardTests.TapAbilitiesFor(abilities, source.Name, wizardLine));
        Assert.Contains("Wizards", chosen.Label);
        Assert.Equal(2, TapCostClassGuardTests.TapAbilitiesFor(abilities, source.Name, line: null).Length);
        Assert.Throws<InvalidOperationException>(() =>
            TapCostClassGuardTests.TapAbilitiesFor(abilities.Where(ability => ability != chosen), source.Name, wizardLine));
    }

    [Fact]
    public void AnotherGameMustPlayTheSameCardAndLine()
    {
        const string line = "Tap two untapped Wizards you control: Target creature gains flying until end of turn.";
        const string proof = "TapCostEffectProofTests.NamedCard";
        TapCostClassGuardTests.RequireOtherTapGame("Crookclaw Elder", line, proof);
        Assert.Throws<InvalidOperationException>(() =>
            TapCostClassGuardTests.RequireOtherTapGame("Crookclaw Elder", line, "UnknownFixture.UnknownTest"));
        Assert.Throws<InvalidOperationException>(() =>
            TapCostClassGuardTests.RequireOtherTapGame("Fixture Without A Card Case", line, proof));
        Assert.Throws<InvalidOperationException>(() => TapCostClassGuardTests.RequireOtherTapGame(
            "Crookclaw Elder", "Tap two untapped Birds you control: Draw a card.", proof));
    }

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
