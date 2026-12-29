using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CreatureAuraOpponentTargetTests
{
    [Fact]
    [Trait("ReleaseCohort", "check")]
    [ThreeSeatProof("Glaring Aegis", 2, OpponentWordings.AnOpponent)]
    public async Task TheEntryTapsTheChosenOpponentsCreature()
    {
        using var game = new TestGame(carol: new());
        var (mine, bobs, carols) = await EnchantAndChoose(game, "Glaring Aegis", "W");
        Assert.False(mine.IsTapped);
        Assert.False(bobs.IsTapped);
        Assert.True(carols.IsTapped);
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    [ThreeSeatProof("War Squeak", 2, OpponentWordings.AnOpponent)]
    public async Task TheEntryStopsOnlyTheChosenOpponentsCreatureFromBlocking()
    {
        using var game = new TestGame(carol: new());
        var (mine, bobs, carols) = await EnchantAndChoose(game, "War Squeak", "R");
        Assert.True(BlockLegality.CanBlock(bobs, mine, game.Services.Effects));
        Assert.False(BlockLegality.CanBlock(carols, mine, game.Services.Effects));
    }

    // CR 109.5, 603.3d: use the Aura's controller to choose a creature from either opponent's battlefield.
    private static async Task<(Permanent Mine, Permanent Bobs, Permanent Carols)> EnchantAndChoose(
        TestGame game, string name, string mana)
    {
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, aura, mine));
        IReadOnlyList<object> offered = [];
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered = [.. request.LegalCandidates];
            return [carols];
        };

        await game.ResolveAsync();
        Assert.Same(mine, aura.AttachedTo);
        Assert.Equal(2, offered.Count);
        Assert.Contains(bobs, offered);
        Assert.Contains(carols, offered);
        return (mine, bobs, carols);
    }
}
