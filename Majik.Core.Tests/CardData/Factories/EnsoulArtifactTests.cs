using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// The printed card of Ensoul Artifact. Its animation is proved in real games by <c>AttachedAnimationInAGameTests</c>.
/// </summary>
public class EnsoulArtifactTests
{
    private readonly TestGame _game = new();

    [Fact]
    public void Ensoul_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Ensoul Artifact", _game.Alice);

        c.Should().BeOfType<Enchantment>();
        c.Name.Should().Be("Ensoul Artifact");
        c.HasSubtype(CardSubtype.Aura).Should().BeTrue();
        c.ManaCost.Should().Be("{1}{U}");
        c.Owner.Should().BeSameAs(_game.Alice);
        c.Controller.Should().BeSameAs(_game.Alice);
    }
}
