using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "U")]
public class MasterOfEtheriumFactoryTests
{
    // CR 208.2a, 604.3, 611.3b, 613.4a/c. The count works in every zone. The bonus applies only
    // on the battlefield, even when the source starts there without an entry event.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void CountsItselfButChangesOnlyOtherArtifactCreaturesYouControl(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var bear = (Creature)game.Place(you, "Grizzly Bears");
        var theirs = (Creature)game.Place(game.Players[^1], "Memnite");
        var master = (Creature)game.Place(you, "Master of Etherium");

        master.Name.Should().Be("Master of Etherium");
        master.ManaCost.Should().Be("{2}{U}");
        master.HasType(CardType.Creature).Should().BeTrue();
        master.HasType(CardType.Artifact).Should().BeTrue();
        master.HasSubtype(CardSubtype.Vedalken).Should().BeTrue();
        master.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
        master.Owner.Should().BeSameAs(you);
        master.Controller.Should().BeSameAs(you);
        CardCounts.CountArtifactsControlled(you).Should().Be(1);
        Size(master).Should().Be((1, 1));

        var mine = (Creature)game.Enter(you, "Memnite");
        var thopter = (Creature)game.Enter(you, "Ornithopter");
        Size(master).Should().Be((3, 3));
        Size(mine).Should().Be((2, 2));
        Size(thopter).Should().Be((1, 3));
        Size(bear).Should().Be((2, 2));
        Size(theirs).Should().Be((1, 1));

        game.Leave(master, ZoneType.Graveyard);
        Size(master).Should().Be((2, 2));
        Size(mine).Should().Be((1, 1));
        Size(thopter).Should().Be((0, 2));
        game.Leave(thopter, ZoneType.Exile);
        Size(master).Should().Be((1, 1));
    }

    private static (int, int) Size(Creature card) => (card.GetPower(), card.GetToughness());
}
