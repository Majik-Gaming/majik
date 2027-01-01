using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    /// <summary>The next step that actually begins, including in another combat or turn (CR 511.2, 603.7b, 725.2e).</summary>
    internal record DelayedActionProgram(DateTime Created, string Text, TokenFateAction Action, TokenFateTiming Timing)
        : DelayedObjectProgram(Created, Text)
    {
        protected override StepStateType Step => Timing == TokenFateTiming.EndOfCombat ? StepStateType.EndOfCombat : StepStateType.End;
        protected override bool ControllersStepOnly => Timing == TokenFateTiming.YourNextEndStep;

        protected override ValueTask Resolve(About about, ResolutionContext ctx)
        {
            if (Action == TokenFateAction.Sacrifice) return NextEndStep.SacrificeTracked(about, ctx);
            if (Action == TokenFateAction.Exile) return EndOfCombat.ExileTracked(about, ctx);
            var present = about.StillThere.Where(static card => card.IsPresentOnBattlefield).ToList<ICard>();
            if (present.Count == 0) return ValueTask.CompletedTask;
            return Action switch
            {
                TokenFateAction.Destroy => Fx.MoveToGraveyardAsync(present, ZoneMoveReason.Destroy, ctx),
                TokenFateAction.ReturnToHand => Fx.BounceToHandAsync(present, ctx, ResolvingGame.Zones(ctx, null)),
                TokenFateAction.PutOnTop => LibraryPlace.Top.PutAsync(new EffectContext(ctx, ctx.SourceCard), present, departedOwner: null),
                _ => throw new ArgumentOutOfRangeException(nameof(Action)),
            };
        }
    }

    internal sealed record EndOfCombatExileProgram(DateTime Created, string Text)
        : DelayedActionProgram(Created, Text, TokenFateAction.Exile, TokenFateTiming.EndOfCombat);

    internal sealed record EndOfCombatSacrificeProgram(DateTime Created, string Text)
        : DelayedActionProgram(Created, Text, TokenFateAction.Sacrifice, TokenFateTiming.EndOfCombat);
}
