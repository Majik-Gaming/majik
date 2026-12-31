using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class GeneralKudroReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KudroExilesOnHisOwnArrivalAndCanPayWithHimself(int seats)
    {
        foreach (var removeAnthem in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var rivalCard = game.Place(foe, "Forest", ZoneType.Graveyard);
            var ownCard = game.Place(you, "Forest", ZoneType.Graveyard);
            var rival = (Permanent)game.Place(foe, "Hill Giant");
            var anthem = game.Place(foe, "Glorious Anthem");
            game.Script(you).QueueTargets([rivalCard]);
            var kudro = (Permanent)await game.EnterAsync(you, "General Kudro of Drannith");
            var scripts = game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player));
            Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(you, scripts, game.Context()));
            var request = Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.Equal(new object[] { rivalCard }, request.LegalCandidates);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, rivalCard.Zone);
            Assert.Equal(ZoneType.Graveyard, ownCard.Zone);

            var human = (Permanent)game.Place(you, "Elite Vanguard");
            Assert.Equal((3, 2), (human.GetEffectivePower(), human.GetEffectiveToughness()));
            Assert.Equal((4, 4), (rival.GetEffectivePower(), rival.GetEffectiveToughness()));
            game.AddMana(you, "CC");
            game.Script(you).QueueChoice(_ => [kudro, human]);
            var destroy = Assert.Single(kudro.EffectiveAbilities.OfType<ActivatedAbility>());
            Assert.True(await game.ActivateAsync(you, destroy, rival));
            Assert.Equal(ZoneType.Graveyard, kudro.Zone);
            Assert.Equal(ZoneType.Graveyard, human.Zone);
            Assert.Equal(ZoneType.Battlefield, rival.Zone);
            if (removeAnthem)
                game.Leave(anthem, ZoneType.Hand);

            // Rule 608.2b: power is a targeting restriction, so it is checked again on resolution.
            await game.ResolveAsync();
            Assert.Equal(removeAnthem ? ZoneType.Battlefield : ZoneType.Graveyard, rival.Zone);
        }
    }
}
