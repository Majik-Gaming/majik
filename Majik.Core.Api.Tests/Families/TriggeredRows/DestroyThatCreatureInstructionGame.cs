using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DestroyThatCreatureInstructionGame : TriggerInstructionGame
{
    internal override string Id => "destroy-that-creature";
    internal override IReadOnlyList<string> Words => [DestroyThatCreatureRow.Words];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        head == WatchedCombatDamageEventGame.HitsYou ? null
            : "CR 510.2, 608.2c: 'that creature' is the creature whose combat damage reached you.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var dealers = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed).OfType<TriggeredAbility>()
            .Where(firing => firing.Source == source)
            .Select(firing => Assert.IsAssignableFrom<Permanent>(firing.TriggeringObject?.Card)).ToArray();
        Assert.All(dealers, dealer => Assert.Equal(ZoneType.Battlefield, dealer.Zone));
        return times =>
        {
            Assert.Equal(times, dealers.Length);
            Assert.All(dealers, dealer => Assert.Equal(ZoneType.Graveyard, dealer.Zone));
        };
    }
}
