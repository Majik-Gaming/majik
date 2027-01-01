using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class DelayedCombatActivationGame
{
    private const string EquipmentPassage = "Equipped creature can't be blocked this turn. Sacrifice it at the beginning of the next end step.";

    internal static bool ReadsEquipment(string line) => line.EndsWith(EquipmentPassage, StringComparison.Ordinal);

    internal static bool Reads(string line) => ReadsEquipment(line)
        || line.EndsWith(" at end of combat.", StringComparison.Ordinal)
        && (line.Contains(": Destroy target blocking creature", StringComparison.Ordinal)
            || line.Contains(" can't be blocked this turn. Destroy it", StringComparison.Ordinal));

    internal static ActivatedAbility AbilityFor(Permanent source, string line)
    {
        var abilities = source.Abilities.OfType<ActivatedAbility>().ToArray();
        return abilities is [var only] ? only : Assert.Single(abilities, ability => ability.Label == line);
    }

    internal static async Task Play(TestGame game, Player you, Permanent source, string line, ActivatedAbility? ability,
        bool late = false, bool blink = false, bool sourceLeaves = false, bool replaced = false, Action? onStack = null,
        bool shortOfMana = false)
    {
        if (ReadsEquipment(line))
        {
            Assert.NotNull(ability);
            await PlayEquipment(game, you, source, ability, onStack);
            return;
        }

        var foe = game.Players.Last(player => player != you);
        var grantsPassage = line.Contains("can't be blocked", StringComparison.Ordinal);
        var takesSource = line.Contains("and this creature", StringComparison.Ordinal);
        var target = TriggerEventGame.Creature(game, grantsPassage ? you : foe);
        var attacker = grantsPassage ? target : TriggerEventGame.Creature(game, you);
        var cost = line[..(line.IndexOf(": ", StringComparison.Ordinal) + 2)];
        var payment = new SimpleActivationGame(game, you, source, cost + "You gain 1 life.");
        game.SetTurn(you, turn: 2);
        if (!grantsPassage)
        {
            await WatchedAttackCohortInAGameTests.Declare(game, you, (attacker, foe));
            var proposal = new BlockPlan([new(target, attacker)]);
            var request = new BlockRequest(foe, [attacker], [target]);
            Assert.Null(request.Check(proposal));
            using var scope = game.Game.EnterScope();
            BlockDeclaring.Commit([new BlockProposal(request) { Declared = proposal, Checked = true }], game.Game.Combat!,
                game.Services.EventBus);
        }
        if (late) await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.NotNull(ability);
        payment.Arrange(withMana: !shortOfMana);
        if (shortOfMana)
        {
            Assert.False(await payment.ActivateAsync(ability, target));
            Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
            return;
        }
        Assert.True(await payment.ActivateAsync(ability, target));
        payment.CheckPaid();
        var originalSource = source.Ref;
        onStack?.Invoke();
        await game.ResolveAsync();
        Assert.True(target.IsPresentOnBattlefield);
        var delayed = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        Assert.Same(you, delayed.Controller);
        var sourceZone = source.Zone;
        var sourceCanLeave = takesSource && !sourceLeaves && sourceZone == ZoneType.Battlefield && source.Ref == originalSource;
        if (grantsPassage)
        {
            var blocker = TriggerEventGame.Creature(game, foe);
            Assert.False(BlockLegality.CanBlock(blocker, target, game.Services.Effects));
            Assert.True(BlockLegality.CanBlock(blocker, TriggerEventGame.Creature(game, you), game.Services.Effects));
        }
        if (late)
        {
            await game.BeginStepAsync(StepStateType.PostCombatMain);
            Assert.True(target.IsPresentOnBattlefield);
            game.SetTurn(foe, turn: 3);
        }
        if (blink)
        {
            var before = target.Ref;
            game.Leave(target, ZoneType.Exile);
            game.Enter(target.Owner!, target);
            Assert.NotEqual(before, target.Ref);
        }
        if (replaced)
            game.Services.Replacements.Register(new Majik.Core.Effects.LambdaReplacement<Majik.Core.Effects.ZoneMoveIntent>(
                (intent, _) => intent.Card == target && intent.ToZone == ZoneType.Graveyard,
                (intent, _) => intent with { ToZone = ZoneType.Exile }));
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.Equal(blink ? ZoneType.Battlefield : replaced ? ZoneType.Exile : ZoneType.Graveyard, target.Zone);
        Assert.Equal(sourceLeaves ? ZoneType.Exile : sourceCanLeave
            ? ZoneType.Graveyard : sourceZone, source.Zone);
        Assert.Equal((blink || replaced ? 0 : 1) + (sourceCanLeave ? 1 : 0), moves.Count(move =>
            move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard));
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>(),
            delay => delay.Source == source);
    }

    private static async Task PlayEquipment(TestGame game, Player you, Permanent source, ActivatedAbility ability, Action? onStack)
    {
        var host = TriggerEventGame.Creature(game, you);
        var other = TriggerEventGame.Creature(game, you);
        var blocker = TriggerEventGame.Creature(game, game.Players.Last(player => player != you));
        using (game.Game.EnterScope()) source.AttachTo(host);
        game.SetTurn(you, turn: 2);
        Assert.True(await game.ActivateAsync(you, ability));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        onStack?.Invoke();
        await game.ResolveAsync();

        Assert.False(BlockLegality.CanBlock(blocker, host, game.Services.Effects));
        Assert.True(BlockLegality.CanBlock(blocker, other, game.Services.Effects));
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(host.IsPresentOnBattlefield);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Graveyard, host.Zone);
        Assert.True(other.IsPresentOnBattlefield);
    }
}
