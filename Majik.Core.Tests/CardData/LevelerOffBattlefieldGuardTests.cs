using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class LevelerOffBattlefieldGuardTests
{
    [Fact]
    public void ALevelersBandAbilitiesCannotBeBorrowedFromExile()
    {
        var repository = EmbeddedCardRepository.Shared;
        var levelers = repository.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Layout == "leveler").DistinctBy(row => row.Name).ToList();
        levelers.Count.Should().BeGreaterThanOrEqualTo(25);
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var cauldron = game.Place(game.Alice, "Agatha's Soul Cauldron");
        foreach (var row in levelers)
        {
            var exiled = game.Place(game.Bob, row.Name, ZoneType.Exile);
            var grants = GrantedActivatedAbilities.For([exiled], bearer, game.Alice, cauldron, repository.GetByName);
            grants.Where(ability => ability is not ActivatedAbility activation
                || activation.Label?.StartsWith(LevelUpFamily.Keyword, StringComparison.Ordinal) != true)
                .Should().BeEmpty(row.Name);
            if ((exiled as Card)?.Definition?.Layout == Layout.Leveler)
                grants.Should().ContainSingle(row.Name);
        }
    }
}
