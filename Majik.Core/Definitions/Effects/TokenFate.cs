using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

/// <summary>The next step this delayed ability waits for (CR 511.2, 513.2, 603.7b).</summary>
public enum TokenFateTiming { EndOfCombat, NextEndStep, YourNextEndStep }

public enum TokenFateAction { Exile, Sacrifice, Destroy, ReturnToHand, PutOnTop }

/// <summary>The printed reference to the entrants (CR 603.7c).</summary>
public enum TokenFateReference { It, ThatToken, TheToken, Them, ThoseTokens, TheTokens }

/// <summary>One delayed ability for the exact objects the instruction created (CR 400.7, 603.7c–e).</summary>
public sealed record TokenFate(TokenFateAction Action, TokenFateTiming Timing, TokenFateReference Reference) : IDefinitionData
{
    internal const string EndOfCombat = " at end of combat";
    internal const string NextEndStep = " at the beginning of the next end step";
    internal const string YourNextEndStep = " at the beginning of your next end step";

    internal string Sentence => CardText.Families.SliceInfo.Sentence(ActionWords(Action, Timing, Reference switch
    {
        TokenFateReference.It => "it",
        TokenFateReference.ThatToken => "that token",
        TokenFateReference.TheToken => "the token",
        TokenFateReference.Them => "them",
        TokenFateReference.ThoseTokens => "those tokens",
        TokenFateReference.TheTokens => "the tokens",
        _ => throw new ArgumentOutOfRangeException(nameof(Reference)),
    }));

    internal static string TimingWords(TokenFateTiming timing) => timing switch
    {
        TokenFateTiming.EndOfCombat => EndOfCombat,
        TokenFateTiming.NextEndStep => NextEndStep,
        TokenFateTiming.YourNextEndStep => YourNextEndStep,
        _ => throw new ArgumentOutOfRangeException(nameof(timing)),
    };

    internal static string ActionWords(TokenFateAction action, TokenFateTiming timing, string subject,
        bool plural = false, bool timingFirst = false)
    {
        var instruction = action switch
        {
            TokenFateAction.Exile => $"exile {subject}",
            TokenFateAction.Sacrifice => $"sacrifice {subject}",
            TokenFateAction.Destroy => $"destroy {subject}",
            TokenFateAction.ReturnToHand => $"return {subject} to {(plural ? "their owners' hands" : "its owner's hand")}",
            TokenFateAction.PutOnTop => $"put {subject} on top of its owner's library",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        var step = TimingWords(timing);
        return timingFirst ? $"{step[1..]}, {instruction}" : instruction + step;
    }

    internal string Source => $"new TokenFate(TokenFateAction.{Action}, TokenFateTiming.{Timing}, TokenFateReference.{Reference})";

    internal bool MatchesNumber(bool singular) =>
        (Reference is TokenFateReference.It or TokenFateReference.ThatToken or TokenFateReference.TheToken) == singular;

    internal void Schedule(ResolutionContext ctx, ICard source, About about, TriggerManager? triggers = null) =>
        DelayedActions.Schedule(ctx, source, ctx.Controller, about, Action, Timing, Sentence, triggers);
}
