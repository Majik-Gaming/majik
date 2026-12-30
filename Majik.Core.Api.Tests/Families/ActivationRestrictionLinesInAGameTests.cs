using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ActivationRestrictionLinesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CursedTotem_StopsManaAbilitiesOfCreatures(int seats)
    {
        const string name = "Cursed Totem";
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition>() { [name] = generated.Card!.Definition });
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var mana = Assert.Single(elves.Abilities.OfType<IManaAbility>());
        Assert.True(mana.CanActivate());

        var totem = await game.EnterAsync(game.Alice, name);
        Assert.False(mana.CanActivate());

        game.Leave(totem, ZoneType.Graveyard);
        Assert.True(mana.CanActivate());
    }
}
