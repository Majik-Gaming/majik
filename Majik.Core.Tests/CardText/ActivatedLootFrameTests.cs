using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

[Trait("Category", "Guard")]
public sealed class ActivatedLootFrameTests
{
    [Theory]
    [InlineData("{1}{U}, {T}: Draw a card, then discard a card.", "{1}{U}", true, 1)]
    [InlineData("{S}, {T}: Draw two cards, then discard a card.", "{S}", true, 2)]
    [InlineData("{W/U}: Draw a card, then discard a card.", "{W/U}", false, 1)]
    [InlineData("{T}: Draw two cards, then discard a card.", null, true, 2)]
    public void ReadsAndLabelsTheExactOrderedFrame(string printed, string? mana, bool tap, int count)
    {
        using var game = new TestGame();
        var shape = Assert.IsType<ActivatedLoot>(ActivatedLoot.Read(printed));
        Assert.Equal((mana, tap, count), (shape.Mana, shape.Tap, shape.Draws));
        var frame = shape.Definition();
        var steps = Assert.IsType<EffectDef.Sequence>(frame.Effect).Steps;
        Assert.Collection(steps,
            draw => Assert.Equal(QuantityDef.Of(count), Assert.IsType<EffectDef.Draw>(draw).Count),
            discard => Assert.Equal(1, Assert.IsType<EffectDef.Discard>(discard).Count));
        Assert.Equal(shape, ActivatedLoot.Of(frame));

        var source = game.Game.CreateCard(game.Alice, "Island");
        var ability = frame.Bind(source, game.Alice, shape.Render());
        Assert.Equal(printed, ability.Label);
        Assert.Empty(frame.Targets);
        Assert.Null(ActivatedLoot.Of(frame with { Boast = true }));
        Assert.Null(ActivatedLoot.Of(frame with { MaxSpeed = true }));
        Assert.Null(ActivatedLoot.Of(frame with { ActivatedFrom = ZoneType.Graveyard }));
        Assert.Null(ActivatedLoot.Of(new ActivatedAbilityDef(frame.Costs, default,
            new EffectDef.Sequence(new Seq<EffectDef>(steps.Reverse())), TimingDef.AnyTime)));
    }

    [Theory]
    [InlineData("{1}, {T}: Draw a card, then discard a card. Activate only as a sorcery.")]
    [InlineData("{1}, {T}: Draw a card, then discard a card at random.")]
    [InlineData("{1}, {T}: Draw a card, then discard two cards.")]
    [InlineData("{1}, {T}: Draw a card, then you may discard a card.")]
    [InlineData("{1}, {T}: Draw three cards, then discard a card.")]
    [InlineData("{T}: Discard a card, then draw a card.")]
    [InlineData("{1}, {T}: Target player draws a card, then discards a card.")]
    [InlineData("{1}, {T}: Draw a card, then discard a card")]
    [InlineData("{X}, {T}: Draw a card, then discard a card.")]
    [InlineData("{100000000000}, {T}: Draw a card, then discard a card.")]
    [InlineData("{A}, {T}: Draw a card, then discard a card.")]
    [InlineData("{T}, {T}: Draw a card, then discard a card.")]
    [InlineData("{1}, {T}, Sacrifice this land: Draw a card, then discard a card.")]
    [InlineData("Ability Word — {T}: Draw a card, then discard a card.")]
    [InlineData(": Draw a card, then discard a card.")]
    public void UnsupportedLinesNeverBecomeADrawOnlyLandAbility(string printed)
    {
        using var game = new TestGame();
        var land = game.Game.CreateCard(game.Alice, "Island");
        var row = new CardEntity { Name = land.Name, TypeLine = "Land", OracleText = printed };
        Assert.Null(ActivatedLoot.Read(printed));
        Assert.False(LandActivatedAbilityBinder.Bind(land, row, game.Alice, game.Services.Effects));
        Assert.Empty(land.Abilities.OfType<ActivatedAbility>());
    }

    [Fact]
    public void APrintedDefinitionAlreadyOnALandIsBoundOnce()
    {
        using var game = new TestGame();
        var land = game.Game.CreateCard(game.Alice, "Desolate Lighthouse");
        var row = EmbeddedCardRepository.Shared.GetByName(land.Name)!;
        var loot = Assert.Single(land.Abilities.OfType<ActivatedAbility>());
        Assert.Equal("{1}{U}{R}, {T}: Draw a card, then discard a card.", loot.Label);
        Assert.NotNull(loot.Definition);
        LandActivatedAbilityBinder.Bind(land, row, game.Alice, game.Services.Effects);
        Assert.Same(loot, Assert.Single(land.Abilities.OfType<ActivatedAbility>()));
    }
}
