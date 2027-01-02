using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6546 — fixed draws, life gain and creature tokens read into the triggered frame and render back as printed
/// (CR 111.3, 121.1, 119.3).
/// </summary>
[Trait("NotAGuard", "unit tests of the effect readers")]
public sealed class TriggeredEffectReadersTests
{
    private static readonly CardEntity Source = new() { Name = "Zz Fixture Warden", TypeLine = "Creature — Bird" };

    private static TriggeredAbilityDef? Read(string line) => Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, Source, out _);

    private static string Render(TriggeredAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        return session.Render(NodeKind.Ability, frame);
    }

    [Theory]
    [InlineData("Whenever this creature attacks, draw a card.", 1)]
    [InlineData("Whenever this creature deals combat damage to a player, draw two cards.", 2)]
    [InlineData("At the beginning of your upkeep, draw five cards.", 5)]
    [InlineData("Whenever a land you control enters, draw three cards.", 3)]
    public void ADraw_IsReadWithItsCountAsAQuantity_AndRendersBack(string line, int count)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.Effect.Should().Be(new EffectDef.Draw(new QuantityDef.Fixed(count)));
        Render(frame).Should().Be(line);
    }

    [Theory]
    [InlineData("When this creature dies, you gain 1 life.", 1, false)]
    [InlineData("Whenever this creature attacks, you gain 3 life.", 3, false)]
    [InlineData("At the beginning of your end step, you gain 12 life.", 12, false)]
    [InlineData("Whenever a land you control enters, you gain 99 life.", 99, false)]
    [InlineData("Whenever this creature attacks, you may gain 2 life.", 2, true)]
    public void ALifeGain_IsReadWithItsAmountAsAQuantity_AndRendersBack(string line, int amount, bool optional)
    {
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.Effect.Should().Be(new EffectDef.GainLife(new QuantityDef.Fixed(amount)));
        frame.Optional.Should().Be(optional);
        Render(frame).Should().Be(line);
    }

    [Theory]
    [InlineData("target player gains 2 life", true)]
    [InlineData("each opponent gains 2 life", false)]
    public void ALifeGainKeepsItsNamedPlayers(string instruction, bool targets)
    {
        var line = $"Whenever this creature attacks, {instruction}.";
        var frame = Read(line);

        frame.Should().NotBeNull();
        Drawers recipients = targets ? new Drawers.Target(0) : new Drawers.Each(DamagedPlayers.Opponents);
        frame!.Effect.Should().Be(new EffectDef.GainLife(new QuantityDef.Fixed(2), recipients));
        frame.Targets.Should().HaveCount(targets ? 1 : 0);
        Render(frame).Should().Be(line);
    }

    // CR 121.1: "a" is one, so "one card" is another way to say it, and the noun agrees with the number.
    [Theory]
    [InlineData("Whenever this creature attacks, draw one card.")]
    [InlineData("Whenever this creature attacks, draw a cards.")]
    [InlineData("Whenever this creature attacks, draw two card.")]
    [InlineData("Whenever this creature attacks, draw six cards.")]
    [InlineData("Whenever this creature attacks, draw cards.")]
    [InlineData("Whenever this creature attacks, draw X cards.")]
    [InlineData("Whenever this creature attacks, draw a card for each creature you control this turn.")]
    [InlineData("Whenever this creature attacks, draw a card, then discard a card at random.")]
    [InlineData("Whenever this creature attacks, draw a card. If you do, discard a card at random.")]
    [InlineData("Whenever this creature attacks, target creature draws a card.")]
    [InlineData("Whenever this creature attacks, you gain 0 life.")]
    [InlineData("Whenever this creature attacks, you gain 01 life.")]
    [InlineData("Whenever this creature attacks, you gain 100 life.")]
    [InlineData("Whenever this creature attacks, you gain X life.")]
    [InlineData("Whenever this creature attacks, you gain life equal to that spell's mana value.")]
    [InlineData("Whenever this creature attacks, you gain 1 life for each creature you control this turn.")]
    [InlineData("Whenever this creature attacks, you gain that much life.")]
    [InlineData("Whenever this creature attacks, gain 1 life.")]
    public void AnotherWording_IsRefusedWhole(string line) => Read(line).Should().BeNull();

    [Fact]
    public void AnOptionalAttackDrawReadsButHasNoProvedLine()
    {
        const string line = "Whenever this creature attacks, you may draw a card.";
        var frame = Read(line);

        frame.Should().NotBeNull();
        frame!.Optional.Should().BeTrue();
        frame.Effect.Should().Be(new EffectDef.Draw(new QuantityDef.Fixed(1)));
        Render(frame).Should().Be(line);
        new TriggeredLineFamily().Read(Source, line).Should().BeNull();
    }

    [Theory]
    [InlineData("create a 5/5 red Dragon creature token with flying")]
    [InlineData("create a 1/1 blue Fish creature token")]
    [InlineData("create a 5/5 red and green Dragon creature token with flying")]
    [InlineData("create a 5/5 red Dragon creature token with haste")]
    public void AFixedCreatureTokenKeepsItsPrintedCharacteristics(string instruction)
    {
        var line = $"Whenever another nontoken Dragon you control enters, {instruction}.";
        var frame = Read(line);
        frame.Should().NotBeNull();
        frame!.Effect.Should().BeOfType<EffectDef.CreateCreatureTokens>();
        Render(frame).Should().Be(line);
    }

    [Theory]
    [InlineData("create a tapped 5/5 red Dragon creature token with flying")]
    [InlineData("create a 5/5 red Dragon creature token named Dragon")]
    [InlineData("create X 5/5 red Dragon creature tokens with flying")]
    public void OtherCreatureTokenShapesStayOutsideTheReader(string instruction) =>
        Read($"Whenever another nontoken Dragon you control enters, {instruction}.").Should().BeNull();

    [Theory]
    [InlineData("Whenever another Dragon you control enters")]
    [InlineData("Whenever a nontoken Dragon an opponent controls enters")]
    [InlineData("Whenever one or more nontoken Dragons you control enter")]
    [InlineData("At the beginning of your upkeep")]
    public void TheTokenEffectDoesNotMakeOtherTriggerHeadsProved(string head)
    {
        var line = $"{head}, create a 5/5 red Dragon creature token with flying.";
        var frame = Read(line);
        frame.Should().NotBeNull();
        new TriggeredLineFamily().Read(Source, line).Should().BeNull();
    }

    [Fact]
    public void TheCountQuantity_IsOneFixedNumber_AndPrintsOnlyWhatItReads()
    {
        var session = Grammar.Engine.Start();

        session.Read<QuantityDef>(NodeKind.Quantity, new Phrase("7")).Should().Be(new QuantityDef.Fixed(7));
        session.Read<QuantityDef>(NodeKind.Quantity, new Phrase("+7")).Should().BeNull();
        session.Read<QuantityDef>(NodeKind.Quantity, new Phrase("seven")).Should().BeNull();
        session.Render(NodeKind.Quantity, new QuantityDef.Fixed(7)).Should().Be("7");
        var tooBig = () => session.Render(NodeKind.Quantity, new QuantityDef.Fixed(100));
        tooBig.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ASignedModifier_IsStillReadAsAModifier_AndNeverAsAQuantity()
    {
        var session = Grammar.Engine.Start();

        session.Read<QuantityDef>(NodeKind.Modifier, new Phrase("+2")).Should().Be(new QuantityDef.Fixed(2));
        session.Read<QuantityDef>(NodeKind.Quantity, new Phrase("+2")).Should().BeNull();
        session.Render(NodeKind.Modifier, new QuantityDef.Fixed(2)).Should().Be("+2");
    }

    [Fact]
    public void ADrawAndALifeGain_AreWrittenAsSourceWithTheirAmount()
    {
        var writer = new DefinitionSourceWriter("Zz Fixture Warden");

        new EffectDef.Draw(new QuantityDef.Fixed(2)).SourceIn(writer).Should().Be("new EffectDef.Draw(new QuantityDef.Fixed(2))");
        new EffectDef.GainLife(new QuantityDef.Fixed(3)).SourceIn(writer).Should().Be("new EffectDef.GainLife(new QuantityDef.Fixed(3))");
        new EffectDef.Draw(QuantityDef.AnnouncedX).SourceIn(writer).Should().Be("new EffectDef.Draw(QuantityDef.AnnouncedX)");
    }
}
