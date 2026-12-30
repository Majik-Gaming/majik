using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class StandingRulesThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Linvala, Keeper of Silence", 2, OpponentWordings.AnOpponent)]
    public async Task TheLockFollowsBothCurrentOpponents()
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        var linvala = (Permanent)await game.EnterAsync(game.Alice, "Linvala, Keeper of Silence");
        var elves = game.Players.Select(player => game.Place(player, "Llanowar Elves"))
            .Select(card => Assert.Single(card.Abilities.OfType<IManaAbility>())).ToArray();
        Assert.Equal(new[] { false, true, true }, elves.Select(ActivatedAbilityRestrictions.IsManaAbilityRestricted));

        game.Services.Effects.Register(ControlEffects.Gain(linvala, game.Carol));
        Assert.Equal(new[] { true, true, false }, elves.Select(ActivatedAbilityRestrictions.IsManaAbilityRestricted));
    }

    [Fact]
    [ThreeSeatProof("Fiendish Duo", 2, OpponentWordings.AnOpponent)]
    public async Task BothOpponentsTakeDoubleDamage()
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        await game.EnterAsync(game.Alice, "Fiendish Duo");
        var creature = game.Place(game.Bob, "Grizzly Bears");
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, creature));
        Assert.Equal(2, DamageFunnel.Deal(game.Bob, 1, creature));
        Assert.Equal(2, DamageFunnel.Deal(game.Carol, 1, creature));
    }
}
