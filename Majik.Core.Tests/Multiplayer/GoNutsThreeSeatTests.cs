using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GoNutsThreeSeatTests
{
    [Fact]
    [Trait("ReleaseCohort", "check")]
    [ThreeSeatProof("Go Nuts!", 2, OpponentWordings.AnOpponent, 2)]
    public async Task ATeammateCanFightEitherOpponentsCreature()
    {
        foreach (var index in new[] { 1, 2 })
        {
            using var game = new TestGame(carol: new());
            var you = game.Alice;
            var card = game.Place(you, "Go Nuts!", ZoneType.Hand);
            var fighter = (Permanent)game.Place(you, "Hill Giant");
            var opponents = game.Players.Skip(1).Select(seat => game.Place(seat, "Hill Giant")).ToArray();
            var chosen = opponents[index - 1];
            var other = opponents[2 - index];
            game.SetTurn(you);
            game.AddMana(you, "G");
            game.Script(you).QueueModes([0, 1]);
            game.Script(you).OtherTargets = request => request.LegalCandidates.Contains(fighter) ? [fighter] : [chosen];
            var way = Assert.Single(CastOptions.Candidates(you, game.Context(), only: card), way => way.Id == "normal-teamwork");

            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AdditionalCosts: way.Additional)
                { PermissionOfferId = way.Id }));
            await game.ResolveAsync();

            var offered = game.Script(you).TargetRequestsSeen[^1].LegalCandidates;
            Assert.Equal(2, offered.Count);
            Assert.All(opponents, foe => Assert.Contains(foe, offered));
            Assert.True(fighter.IsTapped);
            Assert.Equal(4, fighter.GetEffectivePower());
            Assert.Equal(ZoneType.Battlefield, fighter.Zone);
            Assert.Equal(ZoneType.Graveyard, chosen.Zone);
            Assert.Equal(ZoneType.Battlefield, other.Zone);
        }
    }
}
