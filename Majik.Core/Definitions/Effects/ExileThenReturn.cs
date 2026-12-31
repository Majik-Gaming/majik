using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

/// <summary>When the exiled cards come back.</summary>
public enum ReturnTime
{
    /// <summary>In the same resolution, right after the exile (CR 608.2c).</summary>
    Now,
    /// <summary>By one delayed triggered ability at the beginning of the next end step (CR 603.7a, 513.1).</summary>
    NextEndStep,
}

/// <summary>Under whose control the cards come back.</summary>
public enum ReturnedUnder
{
    /// <summary>"Under its owner's control" (CR 110.2a).</summary>
    Owner,
    /// <summary>"Under your control": the controller of the spell or ability as it resolved (CR 603.7d, 603.7e).</summary>
    You,
}

/// <summary>How the printed words name the cards they return. It changes the words only.</summary>
public enum ReturnNoun
{
    It,
    ThatCard,
    Them,
    ThoseCards,
    TheExiledCards,
}

public abstract partial record EffectDef
{
    /// <summary>"Exile [who], then return it to the battlefield under its owner's control", at once or at the next end step:
    /// every permanent named that is still on the battlefield is exiled at the same time (CR 603.10a), and each card
    /// that is then in exile returns as a new object (CR 400.7), all of them at the same time (CR 603.6a). A token does
    /// not return (CR 111.7), and neither does a card a replacement sent elsewhere (CR 614.6). The targets are rechecked
    /// before this reads them (CR 608.2b).</summary>
    public sealed record ExileThenReturn(Affected Who, ReturnTime When, ReturnedUnder Under) : EffectDef
    {
        /// <summary>"Tapped" (CR 110.5b).</summary>
        public bool Tapped { get; init; }

        /// <summary>"With a +1/+1 counter on it": the counter is on it as it enters (CR 122.6, 614.1c).</summary>
        public (CounterType Type, int Amount)? With { get; init; }

        /// <summary>The noun the return names the cards by. Words only.</summary>
        public ReturnNoun Noun { get; init; } = ReturnNoun.It;

        /// <summary>"At the beginning of the next end step, return ...": the time is printed first. Words only.</summary>
        public bool TimeFirst { get; init; }

        /// <summary>"Their owners' control", not "their owner's control". Words only.</summary>
        public bool OwnersPlural { get; init; }

        internal override string? SelfWords => Who.SelfWords;
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override BotIntent Intent => BotIntent.Protection;
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target] ? $"exile {target.Description} and return it" : null;

        /// <summary>Whether <paramref name="permanent"/> comes back under the control of <paramref name="you"/>, who
        /// controls this: a token never does (CR 111.7).</summary>
        public bool ComesBackUnder(Permanent permanent, Players.Player you) =>
            !permanent.IsToken && (Under == ReturnedUnder.You || ReferenceEquals(permanent.Owner, you));

        // An immediate return can also save its target from a spell (CR 608.2b): that is judged as a help to it.
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            this is { When: ReturnTime.NextEndStep, Who: Affected.Target target } ? view.Returned(this, target) : base.ModeWorth(view);

        // It gets its controller a new object: a help to the permanent named (CR 400.7).
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: true, Temporary: false);

        // A counter on what returns at once is a gain of its own.
        public override CastMoment? DescribeCastMoment() =>
            With is null || When != ReturnTime.Now ? new(CastNeed.ThreatenedOwnOrEnters, Who) : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var permanents = OnTheBattlefield(Who, context);
            return permanents.Count == 0 ? ValueTask.CompletedTask : new(ExileAndReturn.Run(this, permanents, context));
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var riders = new List<string>(5);
            if (Tapped) riders.Add("Tapped = true");
            if (With is { } with)
            {
                if (with.Type != CounterType.PlusOnePlusOne) return null;
                writer.Namespaces.Add("Majik.Core.Counters");
                riders.Add($"With = (CounterType.PlusOnePlusOne, {DefinitionLiterals.Number(with.Amount)})");
            }
            if (Noun != ReturnNoun.It) riders.Add($"Noun = ReturnNoun.{Noun}");
            if (TimeFirst) riders.Add("TimeFirst = true");
            if (OwnersPlural) riders.Add("OwnersPlural = true");
            var rest = riders.Count == 0 ? "" : $" {{ {string.Join(", ", riders)} }}";
            return $"new EffectDef.ExileThenReturn({who}, ReturnTime.{When}, ReturnedUnder.{Under}){rest}";
        }
    }
}
