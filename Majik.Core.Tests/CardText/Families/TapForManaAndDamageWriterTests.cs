using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class TapForManaAndDamageWriterTests
{
    [Theory]
    [InlineData("Land", "land")]
    [InlineData("Artifact", "artifact")]
    public void ThePainfulAndPainlessModes_AreWrittenByDifferentFamilies(string type, string self)
    {
        var card = Written(Row("Fixture Source", type,
            $"{{T}}: Add {{C}}.\n{{T}}: Add {{W}} or {{B}}. This {self} deals 1 damage to you.",
            cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().Equal(
            new TapManaDef(Seq.Of("{C}")),
            new TapManaDef(Seq.Of("{W}", "{B}"), DamageToController: 1));
        DefinitionSource.Write(card).Should().Contain(
            "WithAbility(new TapManaDef(Seq.Of(\"{C}\")))\n        ."
            + "WithAbility(new TapManaDef(Seq.Of(\"{W}\", \"{B}\"), DamageToController: 1))");
    }

    [Theory]
    [InlineData("{T}, Pay 1 life: Add {W} or {B}.")]
    [InlineData("{1}, {T}: Add {W} or {B}. This land deals 1 damage to you.")]
    [InlineData("{T}: Add {W} or {B}. This land deals 2 damage to you.")]
    [InlineData("{T}: Add {W} or {W}. This land deals 1 damage to you.")]
    [InlineData("{T}: Add {W} or {B}. This land deals 1 damage to you. Activate only once each turn.")]
    public void AnotherShape_IsNotRead(string text) =>
        new TapForManaAndDamageFamily().Read(null, text).Should().BeNull();

    [Theory]
    [InlineData("W or B;1", "land", "Activate only once each turn.")]
    [InlineData("W or B;1", "creature", null)]
    [InlineData("W or W;1", "land", null)]
    [InlineData("W or B;2", "land", null)]
    public void AnotherReading_HasNoDefinition(string parameters, string self, string? rest) =>
        new TapForManaAndDamageFamily()
            .Define(new LineReading("tap-for-mana-and-damage", parameters, self, rest)).Should().BeNull();

    [Fact]
    public void NoWriterDropsDamageFromOtherFrames()
    {
        TapManaDef[] unsupported =
        [
            new(Seq.Of("{W}", "{B}"), DamageToController: 2),
            new(Seq.Of("{W}", "{B}"), new CostDef.Mana("{1}"), DamageToController: 1),
            new(Seq.Of("{U}{B}"), new CostDef.Mana("{1}"), DamageToController: 1),
            new(Seq.Of("{U}{B}"), DamageToController: 1),
            new(Seq.Of("{W}", "{C}"), DamageToController: 1),
            new(Seq.Of("{W}", "{W}"), DamageToController: 1),
        ];
        foreach (var ability in unsupported)
        {
            var write = () => DefinitionSource.Write(Hand(ability));
            write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
        }
    }

    /// <summary>No printed line the frame stands for has both a mana price and a damage rider, so the build refuses the pair
    /// and never drops one of them.</summary>
    [Theory]
    [InlineData("{1}", 1)]
    [InlineData(null, -1)]
    public void TheFrame_RefusesAShapeItCannotBuild(string? price, int damage)
    {
        using var game = new TestGame();
        var definition = CardDefinition.Land("Fixture Source").WithAbility(
            new TapManaDef(Seq.Of("{W}", "{B}"), price is null ? null : new CostDef.Mana(price), damage));

        var build = () => DefinitionBuild.Build(definition, game.Alice);

        build.Should().Throw<Exception>().Which.Should().Match(e => e is InvalidOperationException || e is ArgumentOutOfRangeException);
    }
}
