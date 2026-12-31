using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class TimedTopPlaySpellSteps
{
    internal static bool ReturnsThenExiles(string text) => text ==
        "Return up to one target artifact or enchantment card from your graveyard to the battlefield. "
        + "Exile the top two cards of your library. Until the end of your next turn, you may play those cards.";

    // CR 608.2b-c: an illegal sole target stops both instructions. Choosing no targets lets the spell resolve.
    internal static async Task ReturnAndExile(TestGame game, ICard spell, bool choose, bool remove)
    {
        var you = game.Alice;
        game.SetTurn(you, turn: 1);
        var artifact = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        var top = you.Zones.Library.CardsView.Take(2).Cast<Card>().ToArray();
        Assert.Equal(2, top.Length);

        if (!choose) game.Script(you).QueueTargets([]);
        Assert.True(await game.CastAsync(you, spell, choose ? [artifact] : []));
        if (remove)
        {
            var crypt = game.Place(game.Bob, "Tormod's Crypt");
            Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(crypt.Abilities.OfType<ActivatedAbility>()), you));
        }

        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        var fromLibrary = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile).ToArray();
        if (remove)
        {
            Assert.Equal(ZoneType.Exile, artifact.Zone);
            Assert.Empty(fromLibrary);
            Assert.All(top, card => Assert.Equal(ZoneType.Library, card.Zone));
            return;
        }

        Assert.Equal(choose ? ZoneType.Battlefield : ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(top, fromLibrary.Select(move => move.Card).Cast<Card>());
        if (choose)
        {
            var relevant = moves.Where(move => move.Card == artifact || fromLibrary.Contains(move));
            Assert.Equal(new[] { artifact, top[0], top[1] }, relevant.Select(move => move.Card));
        }
        await game.BeginStepAsync(StepStateType.Cleanup);
        Assert.All(top, card => Assert.Same(you, card.RuntimeExileLandPlayAllowedPlayer));
        await game.RunTurnAsync(you, turn: game.Players.Count + 1);
        Assert.All(top, card => Assert.Null(card.RuntimeExileLandPlayAllowedPlayer));
    }

    internal static bool PumpsThenExiles(string text) => text ==
        "Target creature gets +3/+1 and gains haste until end of turn. "
        + "Exile the top card of your library. You may play it until your next end step.";

    internal static async Task PumpAndExile(TestGame game, ICard spell, bool remove)
    {
        var you = game.Alice;
        game.SetTurn(you, turn: 1);
        var target = (Creature)game.Place(you, "Grizzly Bears");
        var top = (Card)you.Zones.Library.CardsView.First();
        Assert.True(await game.CastAsync(you, spell, target));
        if (remove)
        {
            var bounce = game.Place(game.Bob, "Unsummon", ZoneType.Hand);
            game.AddMana(game.Bob, "U");
            Assert.True(await game.CastAsync(game.Bob, bounce, target));
        }

        var pumped = false;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == top && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile)
                pumped = target.Power == 5 && target.Toughness == 3 && CombatAbilities.HasHaste(target);
        });
        await game.ResolveAsync();
        if (remove)
        {
            Assert.Equal(ZoneType.Hand, target.Zone);
            Assert.Equal(ZoneType.Library, top.Zone);
            return;
        }

        Assert.True(pumped);
        Assert.Equal(ZoneType.Exile, top.Zone);
        Assert.Same(you, top.RuntimeExileLandPlayAllowedPlayer);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Null(top.RuntimeExileLandPlayAllowedPlayer);
    }
}
