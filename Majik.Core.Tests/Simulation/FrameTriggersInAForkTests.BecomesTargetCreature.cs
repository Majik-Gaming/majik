using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 603.2, 608.2h: a watched permanent's firing names the copy's own creature, in a fork and in a fork of it.
    [Fact]
    public async Task AWaitingFiringNamesTheSameTargetedCreatureAcrossTwoForks()
    {
        using var live = Game();
        live.Place(live.Alice, "Horobi, Death's Wail");
        var bears = live.Place(live.Bob, "Grizzly Bears");
        var growth = live.Place(live.Bob, "Giant Growth", ZoneType.Hand);
        live.SetTurn(live.Bob);
        live.AddMana(live.Bob, "G");
        (await live.CastAsync(live.Bob, growth, bears)).Should().BeTrue();

        var copy = Copy(live.Game, supplied: true);
        var child = Copy(copy.Game, supplied: true);

        foreach (var fork in new[] { copy, child })
        {
            var carried = (TriggeredAbility)fork.Game.Services.Triggers.WaitingOrDelayed.Single();
            carried.TriggeringObject!.Card.Should().BeSameAs(Of(fork.Game, (Permanent)bears));
        }
    }
}
