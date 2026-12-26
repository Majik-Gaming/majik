using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class EachPlayerCreatesTokensThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Koloth, Tribble Hunter", 1, OpponentWordings.EachPlayer)]
    public async Task KolothCreatesTheSameBatchForAllThreePlayers()
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, "Koloth, Tribble Hunter", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{3}{R}");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.End);

        foreach (var seat in game.Players)
        {
            var tokens = seat.Zones.Battlefield.CardsView.OfType<Creature>().Where(card => card.IsToken).ToArray();
            Assert.Equal(2, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.Same(seat, token.Owner);
                Assert.Same(seat, token.Controller);
                Assert.Contains(CardSubtype.Tribble, token.Subtypes);
                Assert.Equal(ManaColor.White, Assert.Single(token.GetEffectiveColors()));
                Assert.Equal((1, 1), token.PrintedPowerToughness);
                Assert.Equal((2, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                Assert.True(CombatAbilities.HasCantBlock(token));
                Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(token));
            });
        }
    }
}
