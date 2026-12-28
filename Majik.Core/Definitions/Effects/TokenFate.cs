using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

/// <summary>The next step this delayed ability waits for (CR 511.2, 513.2, 603.7b).</summary>
public enum TokenFateTiming { EndOfCombat, NextEndStep, YourNextEndStep }

public enum TokenFateAction { Exile, Sacrifice }

/// <summary>The printed reference to the entrants (CR 603.7c).</summary>
public enum TokenFateReference { It, ThatToken, TheToken, Them, ThoseTokens, TheTokens }

/// <summary>One delayed ability for the exact objects the instruction created (CR 400.7, 603.7c–e).</summary>
public sealed record TokenFate(TokenFateAction Action, TokenFateTiming Timing, TokenFateReference Reference) : IDefinitionData
{
    internal const string EndOfCombat = " at end of combat";
    internal const string NextEndStep = " at the beginning of the next end step";
    internal const string YourNextEndStep = " at the beginning of your next end step";

    internal string Sentence => $"{Action} {Reference switch
    {
        TokenFateReference.It => "it",
        TokenFateReference.ThatToken => "that token",
        TokenFateReference.TheToken => "the token",
        TokenFateReference.Them => "them",
        TokenFateReference.ThoseTokens => "those tokens",
        TokenFateReference.TheTokens => "the tokens",
        _ => throw new ArgumentOutOfRangeException(nameof(Reference)),
    }}{Timing switch
    {
        TokenFateTiming.EndOfCombat => EndOfCombat,
        TokenFateTiming.NextEndStep => NextEndStep,
        TokenFateTiming.YourNextEndStep => YourNextEndStep,
        _ => throw new ArgumentOutOfRangeException(nameof(Timing)),
    }}";

    internal string Source => $"new TokenFate(TokenFateAction.{Action}, TokenFateTiming.{Timing}, TokenFateReference.{Reference})";

    internal bool MatchesNumber(bool singular) =>
        (Reference is TokenFateReference.It or TokenFateReference.ThatToken or TokenFateReference.TheToken) == singular;

    internal void Schedule(ResolutionContext ctx, ICard source, About about, TriggerManager? triggers = null)
    {
        // CR 603.7a, 614.6: a replacement can leave the delayed ability with an empty batch.
        if (!ctx.Controller.IsInGame) return;
        triggers = ResolvingGame.Triggers(ctx, triggers)
            ?? throw new InvalidOperationException("A delayed token instruction requires a resolving game.");
        var created = LogicalClockScope.Current.NextTimestamp();
        var text = Sentence;
        TriggerProgram.DelayedObjectProgram program = (Timing, Action) switch
        {
            (TokenFateTiming.EndOfCombat, TokenFateAction.Exile) => new TriggerProgram.EndOfCombatExileProgram(created, text),
            (TokenFateTiming.EndOfCombat, TokenFateAction.Sacrifice) => new TriggerProgram.EndOfCombatSacrificeProgram(created, text),
            (_, TokenFateAction.Exile) => new TriggerProgram.NextEndStepExileProgram(created, text, Timing == TokenFateTiming.YourNextEndStep),
            (_, TokenFateAction.Sacrifice) => new TriggerProgram.NextEndStepSacrificeProgram(created, text, Timing == TokenFateTiming.YourNextEndStep),
            _ => throw new ArgumentOutOfRangeException(nameof(Action)),
        };
        triggers.RegisterDelayed(program.Build(DelayedObjectOperands.Capture(ctx, source, about), ctx.Controller, identity: null));
    }
}
