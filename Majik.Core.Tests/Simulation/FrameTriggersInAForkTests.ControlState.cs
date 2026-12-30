using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class ControlStateCase : ForkCase
    {
        internal override Shape Shape => new(
            new TriggerDef.ControlState(new ConditionDef.YouControlNone(ObjectFilter.Is(CardSubtype.Island))),
            new EffectDef.SacrificeSource(new Affected.ThisObject("this creature")),
            async (game, bearer) => await game.EnterAsync(game.Alice, bearer), Placed: false);
    }

    /// <summary>CR 603.8 — copying a board where the state doesn't hold triggers nothing, in whatever order the copy
    /// is put together; the copy then looks at its own board.</summary>
    [Fact]
    public async Task ACopiedStateTriggerAsksTheCopiedBoard()
    {
        using var live = Game();
        var fish = live.Place(live.Alice, "Dandân");
        var island = live.Place(live.Alice, "Island");
        using var copy = new GameCopy(live);
        using var nested = copy.Fork();
        Assert.Empty(copy.Services.Triggers.QueuedSince(0));
        Assert.Empty(nested.Services.Triggers.QueuedSince(0));
        await copy.MoveAsync(copy.Of(island), ZoneType.Exile);
        Assert.Single(copy.Services.Triggers.QueuedSince(0));
        Assert.Empty(live.Services.Triggers.QueuedSince(0));
        Assert.Empty(nested.Services.Triggers.QueuedSince(0));
        Assert.True(fish.IsPresentOnBattlefield);
    }
}
