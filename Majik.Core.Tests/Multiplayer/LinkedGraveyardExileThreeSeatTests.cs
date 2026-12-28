using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class LinkedGraveyardExileThreeSeatTests
{
    private const string Ship = "S.S. Botany Bay";

    [Fact]
    [ThreeSeatProof(Ship, 1, OpponentWordings.EachOpponent)]
    public async Task BothOpponentsChooseBeforeTheControllerCanStoreACard()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Ship);
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef
            { Effect: EffectDef.Sequence { Steps: [EffectDef.EachPlayerExiles, EffectDef.EachPlayerExiles] } });
        var bob = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var carol = game.Place(game.Carol, "Hill Giant", ZoneType.Graveyard);
        var alice = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Bob).QueueFromPile(bob);
        game.Script(game.Carol).QueueFromPile(options =>
        {
            Assert.Equal(ZoneType.Graveyard, bob.Zone);
            return Assert.Single(options);
        });
        game.Script(game.Alice).QueueFromPile(options =>
        {
            Assert.Equal(ZoneType.Exile, bob.Zone);
            Assert.Equal(ZoneType.Exile, carol.Zone);
            return Assert.Single(options);
        });
        Assert.True(await game.ActivateAsync(game.Alice, activation));
        await game.ResolveAsync();

        Assert.Equal(new[] { bob, carol, alice }, game.Game.ExiledWith(source.Ref));
    }
}
