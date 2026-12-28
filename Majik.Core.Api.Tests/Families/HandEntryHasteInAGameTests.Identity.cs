using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryHasteInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task DeclineAndReplacementProduceNoEntrant(int seats, bool divert)
    {
        using var game = Open(seats);
        var you = game.Alice;
        if (divert) game.Place(game.Bob, "Containment Priest");
        var chosen = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var witness = (Permanent)game.Place(you, "Llanowar Elves");
        var outcome = await ResolveAndBind(game, divert ? chosen : null);

        Assert.Null(outcome);
        Assert.Equal(divert ? ZoneType.Exile : ZoneType.Hand, chosen.Zone);
        Assert.False(chosen.HasEffectiveKeyword("Haste"));
        Assert.False(witness.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ADelayedProgramCanHoldTheCommittedIdentityThroughControlChangesButNotBlink(int seats, bool blink)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var chosen = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var oldObject = chosen.Ref;
        var entrant = Assert.IsType<TriggeringObject>(await ResolveAndBind(game, chosen));

        Assert.Equal(chosen.Ref, entrant.Object);
        Assert.NotEqual(oldObject, entrant.Object);
        Assert.True(chosen.HasEffectiveKeyword("Haste"));
        chosen.ChangeController(game.Bob);
        Assert.True(chosen.HasEffectiveKeyword("Haste"));
        if (blink)
        {
            game.Leave(chosen, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Bob, chosen);
            Assert.NotEqual(entrant.Object, chosen.Ref);
            Assert.False(chosen.HasEffectiveKeyword("Haste"));
        }

        await game.RunTurnAsync(game.Bob);
        Assert.Equal(blink ? ZoneType.Battlefield : ZoneType.Exile, chosen.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CleanupExpiresOnlyThePrintedTurnDuration(int seats, bool timed)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game, Haste + (timed ? " until end of turn" : ""));
        var chosen = (Permanent)game.Place(you, "Llanowar Elves", ZoneType.Hand);
        game.Script(you).QueueFromHand(chosen);
        game.Enter(you, "Forest");
        await game.ResolveAsync();

        Assert.True(chosen.HasSummoningSickness);
        Assert.Null(CombatDeclarationRules.AttackerReason(chosen, you, game.Services.Effects));
        var mana = Assert.Single(chosen.Abilities.OfType<IManaAbility>());
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(chosen, mana)));
        Assert.True(chosen.IsTapped);
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(!timed, chosen.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoSimultaneousLandsAndACopyKeepTheirOwnChoicesAfterTheSourceLeaves(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = PlaceWatcher(game, Haste);
        var first = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var second = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var copyChoice = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var unrelated = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var forest = game.Place(you, "Forest", ZoneType.Hand);
        var island = game.Place(you, "Island", ZoneType.Hand);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCardsTo([new(forest, ZoneType.Battlefield, you), new(island, ZoneType.Battlefield, you),
                new(unrelated, ZoneType.Battlefield, you)]);
            Assert.Equal(2, game.Services.Triggers.PendingCount);
            game.Services.Triggers.PutPendingTriggersOnStack(you);
            var entry = Assert.IsType<StackEntry>(game.Services.Stack.TargetableEntries().First());
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
        }
        game.Leave(source, ZoneType.Exile);
        game.Script(you).QueueFromHand(first);
        game.Script(you).QueueFromHand(second);
        game.Script(game.Bob).QueueFromHand(copyChoice);

        await game.ResolveAsync();

        Assert.All(new[] { first, second, copyChoice }, card =>
        {
            Assert.True(card.IsPresentOnBattlefield);
            Assert.True(card.HasEffectiveKeyword("Haste"));
        });
        Assert.Same(game.Bob, copyChoice.Controller);
        Assert.False(unrelated.HasEffectiveKeyword("Haste"));
    }

    private static async Task<TriggeringObject?> ResolveAndBind(TestGame game, Permanent? chosen)
    {
        var you = game.Alice;
        var source = game.Game.CreateCard(you, "Lightning Bolt");
        var put = Assert.IsType<EffectDef.MayPutFromHand>(HandEntryEffectFamily.Read(SliceInfo.Lower(Entry + Haste)));
        TriggeringObject? result = null;
        game.Script(you).QueueFromHand(chosen);
        game.PushSpell(you, source, new Effect("Put a creature in and bind an existing delayed exile", async resolution =>
        {
            result = await put.ResolveWithEntrant(new EffectContext(resolution, source));
            if (result is not { } entrant) return;

            var program = new TriggerProgram.NextEndStepExileProgram(LogicalClockScope.Current.NextTimestamp(),
                "Exile the entrant at the beginning of the next end step");
            var operands = DelayedObjectOperands.Capture(resolution, source, About.Objects(entrant));
            game.Services.Triggers.RegisterDelayed(program.Build(operands, resolution.Controller, identity: null));
        }));
        await game.ResolveAsync();
        return result;
    }
}
