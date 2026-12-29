using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class MorbidPumpAndDiscardThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Caged Zombie", 1, OpponentWordings.EachOpponent)]
    public async Task ADeathLetsTheZombieDrainBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var zombie = (Permanent)game.Place(game.Alice, "Caged Zombie");
        zombie.ClearSummoningSickness();
        var ability = Assert.Single(zombie.Abilities.OfType<ActivatedAbility>());
        game.Leave(game.Place(game.Carol, "Grizzly Bears"), ZoneType.Graveyard);
        game.AddMana(game.Alice, "{1}{B}");

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal((20, 18, 18), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Fact]
    [ExpectsContainedFault]
    [ThreeSeatProof("Groundling Pouncer", 1, OpponentWordings.AnOpponent)]
    public async Task TheThirdSeatsFlyerAllowsThePouncerToPump()
    {
        using var game = new TestGame(carol: new());
        var pouncer = (Permanent)game.Place(game.Alice, "Groundling Pouncer");
        game.Place(game.Alice, "Air Elemental");
        var ability = Assert.Single(pouncer.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "{G}");

        // CR 102.2, 602.5: a flyer of your own cannot enable the activation.
        Assert.False(await game.ActivateAsync(game.Alice, ability));
        Assert.False(CombatAbilities.HasFlying(pouncer));
        game.Place(game.Carol, "Air Elemental");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal((3, 4), (pouncer.GetEffectivePower(), pouncer.GetEffectiveToughness()));
        Assert.True(CombatAbilities.HasFlying(pouncer));
    }

    [Fact]
    [ThreeSeatProof("Stronghold Rats", 2, OpponentWordings.EachPlayer)]
    public async Task HittingTheThirdSeatMakesEveryPlayerDiscard()
    {
        using var game = new TestGame(carol: new());
        var rats = (Permanent)game.Place(game.Alice, "Stronghold Rats");
        rats.ClearSummoningSickness();
        game.Place(game.Alice, "Island", ZoneType.Library);
        var kept = new List<Card>();
        var discarded = new List<Card>();
        foreach (var seat in game.Players)
        {
            kept.Add(game.Place(seat, "Forest", ZoneType.Hand));
            var chosen = game.Place(seat, "Mountain", ZoneType.Hand);
            discarded.Add(chosen);
            game.Script(seat).QueueFromHand(_ => chosen);
        }
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(rats, game.Carol)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal((20, 20, 18), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
        Assert.All(discarded, card => Assert.Contains(card, card.Owner!.Zones.Graveyard.CardsView));
        Assert.All(kept, card => Assert.Equal(ZoneType.Hand, card.Zone));
    }
}
