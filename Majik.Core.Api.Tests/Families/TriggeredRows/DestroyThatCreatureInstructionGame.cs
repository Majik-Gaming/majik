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
        head == WatchedCombatDamageEventGame.HitsYou
            || at is SelfBecomesTargetEventGame && SelfBecomesTargetEventGame.NamesCreature(head) ? null
            : "CR 608.2c: the event must name one creature that 'that creature' is.";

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
