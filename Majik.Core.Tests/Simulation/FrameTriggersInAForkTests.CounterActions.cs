using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABlightPaymentCanDivergeBetweenForks(bool stacked)
    {
        using var live = Game();
        var elves = live.Place(live.Alice, "Llanowar Elves");
        live.Enter(live.Alice, "Boggart Mischief");
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var accepts = new Agents();
        var declines = new Agents();
        var yes = Copy(live.Game, supplied: true, accepts);
        var no = Copy(yes.Game, supplied: true, declines);
        accepts.BySeat[live.Alice.Id].QueueYesNo(true);
        declines.BySeat[live.Alice.Id].QueueYesNo(false);

        await DriveAsync(yes);
        await DriveAsync(no);

        var paid = yes.Game.Players[0].Zones;
        var declined = no.Game.Players[0].Zones;
        Assert.Contains(paid.Graveyard.CardsView, card => card.Name == elves.Name);
        Assert.Equal(2, paid.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsToken && card.HasSubtype(CardSubtype.Goblin)));
        Assert.Contains(declined.Battlefield.CardsView, card => card.Name == elves.Name);
        Assert.DoesNotContain(declined.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.Equal(ZoneType.Battlefield, elves.Zone);
        Assert.Equal(before, Fingerprint(live.Game));
    }
}
