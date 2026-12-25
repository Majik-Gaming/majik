using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The definition forms of the filter lands (CR 605.1a, 107.4e) and of the lands with "[cost], {T}: Surveil N."
/// (CR 602.2, 701.25): each family yields the shared frame for its printed line.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("the definition record each of the 20 lands' families yields, which WholeCards does not ask")]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class GeneratedFilterAndSurveilLandFormsTests
{
    [Theory]
    [InlineData("Mystic Gate", "W", "U")]
    [InlineData("Sunken Ruins", "U", "B")]
    [InlineData("Graven Cairns", "B", "R")]
    [InlineData("Fire-Lit Thicket", "R", "G")]
    [InlineData("Wooded Bastion", "G", "W")]
    [InlineData("Cascade Bluffs", "U", "R")]
    [InlineData("Twilight Mire", "B", "G")]
    [InlineData("Fetid Heath", "W", "B")]
    [InlineData("Rugged Prairie", "R", "W")]
    [InlineData("Flooded Grove", "G", "U")]
    public void AFilterLine_DefinesOneTapManaFrame_PaidWithItsHybridMana(string name, string a, string b)
    {
        var family = FamilyRegistry.LineFamily("filter-mana");
        var reading = family.LinesOf(name).Should().ContainSingle().Subject;

        Assert.Equal<AbilityDef>([new TapManaDef(
            Seq.Of($"{{{a}}}{{{a}}}", $"{{{a}}}{{{b}}}", $"{{{b}}}{{{b}}}"), new CostDef.Mana($"{{{a}/{b}}}"))], family.Define(reading.Reading)!.Value.ToArray());
    }

    [Theory]
    [InlineData("Fields of Strife", "{2}{R}{W}")]
    [InlineData("Forum of Amity", "{2}{W}{B}")]
    [InlineData("Ominous Asylum", "{4}")]
    [InlineData("Paradox Gardens", "{2}{G}{U}")]
    [InlineData("Savage Mansion", "{4}")]
    [InlineData("Sinister Hideout", "{4}")]
    [InlineData("Spectacle Summit", "{2}{U}{R}")]
    [InlineData("Suburban Sanctuary", "{4}")]
    [InlineData("Titan's Grave", "{2}{B}{G}")]
    [InlineData("University Campus", "{4}")]
    public void APaidSurveilLine_DefinesTheSharedActivatedFrame(string name, string cost)
    {
        var family = FamilyRegistry.LineFamily("pay-and-tap-to-surveil");
        var reading = family.LinesOf(name).Should().ContainSingle().Subject;

        Assert.Equal<AbilityDef>([new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.Mana(cost), new CostDef.TapSelf()), default,
            new EffectDef.LibraryLook(LibraryOperation.Surveil, new QuantityDef.Fixed(1)), TimingDef.AnyTime)], family.Define(reading.Reading)!.Value.ToArray());
    }
}
