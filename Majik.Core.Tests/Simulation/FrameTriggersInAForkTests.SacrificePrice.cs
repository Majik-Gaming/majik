using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AResolvingSacrificePriceIsIndependentInEachFork(bool stacked)
    {
        using var live = Game();
        var forest = live.Place(live.Alice, "Forest");
        var effect = new EffectDef.MayPay(new CostDef.Sacrifice(ObjectFilter.Is(CardSubtype.Forest), 1, "a Forest"),
            otherwise: new EffectDef.SacrificeSource(new Affected.ThisObject("it")), form: EffectDef.PaymentForm.Unless);
        var bearer = Bearer(live.Alice, new TriggerDef.EntersSelf(), effect);
        live.Enter(live.Alice, bearer);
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

        Assert.Contains(yes.Game.Players[0].Zones.Graveyard.CardsView, card => card.Name == forest.Name);
        Assert.Contains(yes.Game.Players[0].Zones.Battlefield.CardsView, card => card.Name == bearer.Name);
        Assert.Contains(no.Game.Players[0].Zones.Graveyard.CardsView, card => card.Name == bearer.Name);
        Assert.Contains(no.Game.Players[0].Zones.Battlefield.CardsView, card => card.Name == forest.Name);
        Assert.Equal(ZoneType.Battlefield, forest.Zone);
        Assert.Equal(before, Fingerprint(live.Game));
    }
}
