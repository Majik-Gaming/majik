using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Fact]
    public async Task FourBotsFinishAGameWithAnOptionalLifeTrigger()
    {
        const string name = "Ajani's Mantra";
        using var game = Seeded(name, 611);
        await game.EnterAsync(game.Alice, name);
        var changes = game.Record<LifeChangedEvent>();

        await Finish(game);

        Assert.Contains(changes, change => change.Player == game.Alice && change.NewLife == change.PreviousLife + 1);
    }

    [Fact]
    public async Task FourBotsFinishAGameWithATargetedGainSpell()
    {
        const string name = "Heroes' Reunion";
        using var game = Seeded(name, 623);
        var changes = game.Record<LifeChangedEvent>();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "GW");

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [])));
        await Finish(game);

        Assert.Contains(changes, change => change.Player == game.Alice && change.NewLife == change.PreviousLife + 7);
    }

    [Fact]
    public async Task FourBotsFinishAGameWithATableWideLifeLoss()
    {
        const string name = "Deathcurse Ogre";
        using var game = Seeded(name, 641);
        var source = (Permanent)game.Place(game.Alice, name);
        var changes = game.Record<LifeChangedEvent>();

        DiesDrawProof.Kill(game, source);
        await Finish(game);

        Assert.Equal(4, changes.Count(change => change.NewLife == change.PreviousLife - 3));
    }

    private static TestGame Seeded(string name, int seed)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        var game = new TestGame(deck, deck, deck, seed, dave: deck, definitions: ReadCard(name));
        foreach (var seat in game.Players) game.SetAgent(seat, Bot(seat, seat == game.Alice, seed));
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        return game;
    }

    private static async Task Finish(TestGame game)
    {
        await game.ResolveAsync();
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 65).WaitAsync(HangGuard.Bound);
        Assert.Single(game.Players, seat => !seat.HasLost);
    }
}
