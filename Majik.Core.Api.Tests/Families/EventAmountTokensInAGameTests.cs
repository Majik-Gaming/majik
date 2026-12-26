using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EventAmountTokensInAGameTests
{
    private const string Elsha = "Elsha, Threefold Master";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ElshaCreatesOneMonkForEachDamageLeftAfterPrevention(int seats)
    {
        using var game = NewGame(seats);
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        MakeThreePower(game, elsha);
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));

        var defender = game.Players[^1];
        await Attack(game, elsha, defender);

        Assert.Equal(18, defender.LifeTotal);
        Assert.Equal(2, Tokens(game.Alice).Length);
        Assert.All(Tokens(game.Alice), monk => Assert.Equal("Monk Token", monk.Name));
    }

    private static void MakeThreePower(TestGame game, Permanent elsha) =>
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(elsha, 2, 0));

    private static TestGame NewGame(int seats) => new(alice: new(Deck: ScenarioKit.Library),
        carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Permanent[] Tokens(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken)];

    private static Task Attack(TestGame game, Permanent attacker, Player defender)
    {
        var controller = attacker.Controller!;
        attacker.ClearSummoningSickness();
        game.Script(controller).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        return game.RunTurnAsync(controller);
    }
}
