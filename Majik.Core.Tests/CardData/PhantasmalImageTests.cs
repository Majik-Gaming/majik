using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class PhantasmalImageTests
{
    [Fact]
    public void ThePrintedCardHasTheCopyReplacementAndNoSeparateTrigger()
    {
        using var game = new TestGame();
        var image = NamedCardFactory.Create("Phantasmal Image", game.Alice).Should().BeOfType<Creature>().Subject;

        image.ManaCost.Should().Be("{1}{U}");
        image.HasSubtype(CardSubtype.Illusion).Should().BeTrue();
        (image.BasePower, image.BaseToughness).Should().Be((0, 0));
        image.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task TakingACopyKeepsItsBodyAndAddsIllusionAndTheTrigger()
    {
        using var game = new TestGame();
        var bear = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(bear);
        var image = (Permanent)await game.EnterAsync(game.Alice, "Phantasmal Image");

        (image.GetEffectivePower(), image.GetEffectiveToughness()).Should().Be((2, 2));
        game.Services.Effects.Compute(image).Subtypes.Should().BeEquivalentTo([CardSubtype.Bear, CardSubtype.Illusion]);
        var trigger = CopyEffects.RebindablePrintedAbilities(image).OfType<TriggeredAbility>().Should().ContainSingle().Subject;
        trigger.Source.Should().BeSameAs(image);
        trigger.ActiveZones.Should().BeEquivalentTo([ZoneType.Battlefield]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnteringWithoutAChosenCopyDoesNotAddTheTrigger(bool hasCandidate)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Glorious Anthem");
        if (hasCandidate) game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(_ => null);
        var image = (Permanent)await game.EnterAsync(game.Alice, "Phantasmal Image");

        image.Zone.Should().Be(ZoneType.Battlefield);
        image.GetEffectiveName().Should().Be("Phantasmal Image");
        CopyEffects.RebindablePrintedAbilities(image).OfType<TriggeredAbility>().Should().BeEmpty();
    }
}
