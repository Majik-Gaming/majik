using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OwnSpellCostInAGameTests
{
    [Fact]
    public async Task ADeathChangesTheOfferedAndPaidCost()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Bone Picker", ZoneType.Hand);
        await MakeFact(game, "death");

        var option = Assert.Single(CastOptions.Candidates(game.Alice, game.Context()),
            offer => ReferenceEquals(offer.Card, spell) && offer.Kind == "Normal");
        Assert.Equal("{B}", option.ManaCost.ToBraceString());
        Assert.False(await game.CastAsync(game.Alice, spell));
        game.AddMana(game.Alice, "B");
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    [Fact]
    public async Task TheSameDeathReducesTheFlashbackPrice()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spell = game.Place(game.Alice, "Diregraf Rebirth", ZoneType.Graveyard);
        var target = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        await MakeFact(game, "death");

        var offered = Assert.Single(CastOptions.Candidates(game.Alice, game.Context()),
            option => option.Card == spell && option.Kind == CastOptions.FlashbackKind);
        Assert.Equal("{4}{B}{G}", offered.ManaCost.ToBraceString());
        game.Script(game.Alice).QueueTargets([target]);
        game.AddMana(game.Alice, "4BG");
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(spell, [], AlternativeCost: offered.Alternative)));
        Assert.True(game.Alice.ManaPool.IsEmpty);

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    // CR 406.3a: a card exiled face down has no characteristics, so it is no creature card.
    [Fact]
    public async Task ACreatureCardExiledFaceDownTakesNothingOff()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Huskburster Swarm", ZoneType.Hand);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Exile);
        var hidden = game.Place(game.Alice, "Hill Giant", ZoneType.Exile);
        Assert.Equal("{5}{B}", Quote(game, spell));

        hidden.MarkExiledFaceDown([]);

        Assert.Equal("{6}{B}", Quote(game, spell));
        game.AddMana(game.Alice, "5B");
        Assert.False(await game.CastAsync(game.Alice, spell));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }
}
