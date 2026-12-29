using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class NettleSentinelTests
{
    [Fact]
    public async Task NettleSentinel_DoesNotUntap_WhileOnTheBattlefield()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]));
        var sentinel = (Permanent)game.Enter(game.Alice, "Nettle Sentinel");
        sentinel.Tap();
        await game.RunTurnAsync(game.Alice);
        Assert.True(sentinel.IsTapped);
        game.Leave(sentinel, ZoneType.Graveyard);
        Assert.False(game.Services.Effects.PreventsUntapDuringStep(sentinel));
    }

    [Theory]
    [InlineData("Llanowar Elves", "G", false, true, true, true)]
    [InlineData("Llanowar Elves", "G", false, true, false, true)]
    [InlineData("Llanowar Elves", "G", false, false, true, true)]
    [InlineData("Llanowar Elves", "G", true, true, true, false)]
    [InlineData("Shock", "R", false, true, true, false)]
    [InlineData("Ornithopter", "", false, true, true, false)]
    public async Task OnlyItsControllersGreenSpellOffersOneUntap(string spellName, string mana, bool opponent,
        bool tapped, bool accept, bool triggers)
    {
        using var game = new TestGame();
        var sentinel = (Permanent)game.Place(game.Alice, "Nettle Sentinel");
        if (tapped) sentinel.Tap();
        var caster = opponent ? game.Bob : game.Alice;
        game.SetTurn(caster);
        var spell = game.Place(caster, spellName, ZoneType.Hand);
        if (mana.Length > 0) game.AddMana(caster, mana);
        if (triggers) game.Script(game.Alice).QueueYesNo(accept);
        var untaps = game.Record<PermanentUntappedEvent>();

        Assert.True(await game.CastAsync(caster, spell, spellName == "Shock" ? [game.Bob] : []));
        await game.ResolveAsync();

        var changed = triggers && tapped && accept;
        Assert.Equal(tapped && !changed, sentinel.IsTapped);
        Assert.Equal(changed ? 1 : 0, untaps.Count);
        Assert.Equal(triggers ? 1 : 0, game.Script(game.Alice).YesNoAsked.Count);
    }
}
