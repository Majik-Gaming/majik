using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GiveControlThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Harmless Offering", 1, OpponentWordings.TargetOpponent, "CCR")]
    [ThreeSeatCase("Wrong Turn", 1, OpponentWordings.TargetOpponent, "CCU")]
    public async Task TheChosenOpponentAloneGetsTheChosenPermanent(string name, string mana)
    {
        using var game = new TestGame(carol: new());
        var caster = game.Alice;
        var recipient = game.Carol!;
        var given = (Permanent)game.Place(caster, "Grizzly Bears");
        var otherCreature = (Permanent)game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, mana);

        Assert.True(await game.CastAsync(caster, spell, recipient, given));
        var slots = game.Script(caster).TargetRequestsSeen;
        Assert.Equal(2, slots.Count);
        Assert.Equal<object>([game.Bob, recipient], slots[0].LegalCandidates);
        await game.ResolveAsync();

        Assert.Same(recipient, given.Controller);
        Assert.Same(caster, given.Owner);
        Assert.Same(game.Bob, otherCreature.Controller);
    }
}
