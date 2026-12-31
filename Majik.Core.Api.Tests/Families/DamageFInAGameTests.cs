using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageFInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PariahRedirectsUnpreventableDamageAndKeepsItsSource(int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Pariah")!;
        var definition = DefinitionGenerator.GenerateReplacing(row).Card?.Definition
            ?? CardDefinition.Enchantment("Pariah", "{2}{W}").WithSubtypes(CardSubtype.Aura).Build();
        var seat = new TestSeat(Deck: ["Plains", "Plains"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition> { ["Pariah"] = definition });
        var host = (Creature)game.Place(game.Alice, "Hill Giant");
        var aura = (Permanent)game.Place(game.Alice, "Pariah");
        var source = game.Place(game.Bob, "Child of Night");
        using var scope = game.Game.EnterScope();
        aura.AttachTo(host);
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);

        await DamageFunnel.DealWithResultAsync(game.Alice, 3, ResolutionContext(), source);
        Assert.Equal((3, 20, 23), (host.Damage, game.Alice.LifeTotal, game.Bob.LifeTotal));

        game.Leave(host, ZoneType.Exile);
        await DamageFunnel.DealWithResultAsync(game.Alice, 3, ResolutionContext(), source);
        Assert.Equal((17, 26), (game.Alice.LifeTotal, game.Bob.LifeTotal));

        Majik.Core.Abilities.ResolutionContext ResolutionContext() =>
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null);
    }
}
