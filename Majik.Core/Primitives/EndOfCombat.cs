using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

/// <summary>CR 603.7, 511.2 - "[do something to] that creature at end of combat".</summary>
internal static class EndOfCombat
{
    /// <summary>
    /// Create the delayed triggered ability that does <paramref name="act"/> to
    /// <paramref name="permanent"/> at the beginning of the next end of combat step, if it is
    /// still the same object and on the battlefield (CR 603.7c).
    /// </summary>
    internal static void Do(
        string text, object source, Player controller, TriggerManager triggers, TriggeringObject permanent,
        Func<ICard, ResolutionContext, ValueTask> act)
    {
        var created = LogicalClockScope.Current.NextTimestamp();
        var about = About.Objects(permanent);
        triggers.RegisterDelayed(new DelayedTriggeredAbility(
            source, controller,
            After(created),
            about,
            effects:
            [
                new Effect(text, async rc =>
                {
                    foreach (var card in about.StillThere.Where(c => c.Zone == ZoneType.Battlefield).ToList())
                        await act(card, rc).ConfigureAwait(false);
                }),
            ]));
    }

    /// <summary>CR 511.2, 603.7: exile these exact objects together at the next end of combat.</summary>
    internal static void Exile(ResolutionContext ctx, ICard source, Player controller, TriggerManager triggers,
        About about)
    {
        if (about.Named.Count == 0) return;
        var program = new TriggerProgram.EndOfCombatExileProgram(LogicalClockScope.Current.NextTimestamp(),
            $"{source.Name}: exile the token at end of combat");
        var creationSource = ctx.SourceObject is { } original && original.CardId == source.InstanceId
            ? (original, ctx.SourceTransformsWhenTriggered)
            : ((source as Card)?.Ref, (source as Card)?.MdfcState?.TransformCount);
        triggers.RegisterDelayed(BuildExile(program, new ExileOperands(source, about, creationSource, false),
            controller, identity: null));
    }

    internal readonly record struct ExileOperands(ICard Source, About About,
        (ObjectRef? Object, int? Transforms) CreationSource, bool ExpiresAtCleanup);

    internal static DelayedTriggeredAbility BuildExile(TriggerProgram.EndOfCombatExileProgram program,
        ExileOperands operands, Player controller, TriggerIdentity? identity)
    {
        var about = operands.About;
        return new(identity, operands.Source, controller, After(program.Created), about,
            [new Effect(program.Text, rc => Fx.MoveToExileAsync(
                about.StillThere.Where(static card => card.Zone == ZoneType.Battlefield).ToList<ICard>(), rc))],
            operands.CreationSource)
        {
            Program = program,
            ExpiresAtCleanup = operands.ExpiresAtCleanup,
        };
    }

    private static EventTriggerCondition<StepStartedEvent> After(DateTime created) =>
        new((e, _) => e.StepType == StepStateType.EndOfCombat && e.Timestamp > created);
}
