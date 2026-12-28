using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 603.3a, 603.10a: a paid sacrifice is carried with the waiting or stacked firing.
    private sealed class SacrificesCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.Sacrifices(ObjectFilter.Is(CardSubtype.Clue), OneOrMore: true),
            new EffectDef.Draw(QuantityDef.Of(1)), (game, _) => CrackClue(game, game.Alice));
    }

    private static async Task CrackClue(TestGame game, Player you)
    {
        game.SetTurn(you);
        var clue = TokenFactory.CreateClue(you, game.Services.Zones);
        var crack = Assert.Single(clue.Abilities.OfType<IActivatedAbility>());
        game.AddMana(you, "2");
        Assert.True(await game.ActivateAsync(you, crack));
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenSacrificeWatcherKeepsItsControllerAndForksItsChoice(bool stacked)
    {
        using var live = Game();
        var frame = new TriggeredAbilityDef(new TriggerDef.Sacrifices(ObjectFilter.Is(CardSubtype.Clue)),
            new EffectDef.Draw(QuantityDef.Of(1))) { Optional = true };
        var source = (Permanent)live.Place(live.Alice, DefinitionBuild.Build(
            CardDefinition.Creature(Fixture, "", 2, 2).WithAbility(frame).Build(), live.Alice));
        source.ChangeController(live.Bob);
        await CrackClue(live, live.Bob);
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);
        var hand = live.Bob.Zones.Hand.Count;

        var accepts = new Agents();
        var declines = new Agents();
        var yes = Copy(live.Game, supplied: true, accepts);
        var no = Copy(yes.Game, supplied: true, declines);
        foreach (var fork in new[] { yes, no })
        {
            Assert.True(fork.State.IsComplete);
            var firing = Assert.IsType<TriggeredAbility>(stacked ? fork.Game.Services.Stack.Top
                : Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Same(fork.Game.Players[1], firing.ControllerWhenTriggered);
            Assert.Equal(source.Ref, firing.SourceObject);
        }

        var yesSeat = accepts.BySeat[live.Bob.Id];
        var noSeat = declines.BySeat[live.Bob.Id];
        yesSeat.QueueYesNo(true);
        noSeat.QueueYesNo(false);
        await DriveAsync(no);
        await DriveAsync(yes);

        Assert.Single(yesSeat.YesNoAsked);
        Assert.Equal(yesSeat.YesNoAsked, noSeat.YesNoAsked);
        Assert.Equal(hand + 1, yes.Game.Players[1].Zones.Hand.Count);
        Assert.Equal(hand, no.Game.Players[1].Zones.Hand.Count);
        Assert.Equal(before, Fingerprint(live.Game));
    }
}
