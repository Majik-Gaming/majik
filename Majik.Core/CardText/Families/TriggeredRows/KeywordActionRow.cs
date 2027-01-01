using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A discovered case within the shared instruction. Its record carries only the arguments particular to the action.</summary>
internal abstract class KeywordActionCase : ITriggeredPartition
{
    internal static ImmutableArray<KeywordActionCase> All { get; } = TriggeredLinePartition.Discover<KeywordActionCase>();
    private static readonly FrozenDictionary<Type, KeywordActionCase> ByKind = All.ToFrozenDictionary(row => row.Kind);

    internal static KeywordActionCase Of(KeywordActionKind kind) => ByKind[kind.GetType()];
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;
    internal abstract Type Kind { get; }
    internal abstract InstructionHost Hosts { get; }
    internal virtual InstructionHost JoinedHosts => 0;
    internal virtual string? JoinedPrefix => null;
    internal virtual string? JoinedSuffix => null;
    internal virtual bool UsesControllerAlone => false;
    internal virtual string? Prefix => null;
    internal virtual string? OptionalQuestion => null;
    /// <summary>The same for one instruction, with its amount where that says more.</summary>
    internal virtual string? QuestionOf(EffectDef.KeywordAction effect) => OptionalQuestion;
    internal virtual string? Suffix => null;
    internal virtual string? NumberedSuffix => null;
    internal virtual string? CountedSuffix => null;
    internal virtual IReadOnlyList<string> OtherReadEnds => [];
    internal virtual bool DrawsForController(EffectDef.KeywordAction effect) => false;
    internal virtual int CardsDrawn(EffectDef.KeywordAction effect, LibraryTakeProbe probe) => 0;
    internal abstract EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session);
    internal abstract bool Matches(EffectDef.KeywordAction effect);
    internal virtual bool TakesTarget(string description) => false;
    internal virtual bool TakesTarget(Affected.Target subject, TargetSpec target) =>
        target is { Max: 1, Min: var min, EachOpponent: false, Description: var description }
        && min == (description.StartsWith("up to one ", StringComparison.Ordinal) ? 0 : 1) && TakesTarget(description);
    internal abstract string Render(EffectDef.KeywordAction effect, IRenderer renderer);
    internal abstract ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context);
    internal virtual int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) => 0;
    /// <summary>Whether the action only adds to counters or tokens that are already there.</summary>
    internal virtual bool UsesOnlyWhatIsThere => false;
    /// <summary>Whether a spell of this action alone would do anything. Null: it always might.</summary>
    internal virtual Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell(EffectDef.KeywordAction effect) => null;
    internal virtual int? TargetValue(EffectDef.KeywordAction effect, Game.GameContext game, object candidate) => null;
    internal virtual string Source(KeywordActionKind action, DefinitionSourceWriter writer) => $"new KeywordActionKind.{Kind.Name}()";
    internal virtual TriggerOffer Needs(EffectDef.KeywordAction effect) => effect.Subject?.AsAntecedent switch
    {
        Referent.Source when effect.Subject?.SelfWords is "it" or "he" or "she" or "they" => TriggerOffer.Source | TriggerOffer.It,
        Referent.Source => TriggerOffer.Source,
        Referent.TriggeringPermanent => TriggerOffer.Object,
        _ => TriggerOffer.None,
    };

    protected static int FixedNumber(ReadOnlySpan<char> words) =>
        int.TryParse(words, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;

    protected static Affected? ReadSubject(string subject, Phrase phrase, Grammar.Session session)
    {
        if (subject is "it" or "he" or "she" or "they" && phrase.Referent is Referent.Source or Referent.DepartedSource)
            return new Affected.ThisObject(subject);
        if (subject is "it" or "that creature" && phrase.Referent == Referent.TriggeringPermanent)
            return new Affected.TriggeringPermanent(subject);
        var target = SliceInfo.Lower(subject);
        if (target.StartsWith("target ", StringComparison.Ordinal) || target.StartsWith("up to one target ", StringComparison.Ordinal))
            return session.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = target });
        if (subject == WholeLineFamily.OwnName || !SelfReference.IsWholeReference(subject, phrase.Card)) return null;
        return new Affected.ThisObject(subject.StartsWith("This ", StringComparison.Ordinal) ? SliceInfo.Lower(subject) : subject);
    }

    protected static string SubjectWords(Affected? subject, IRenderer renderer) =>
        subject?.InstructionWords(renderer) ?? throw new InvalidOperationException("The action needs a named subject.");
}

internal abstract class KeywordActionCase<TKind> : KeywordActionCase where TKind : KeywordActionKind
{
    internal sealed override Type Kind => typeof(TKind);
}

/// <summary>One exposed row for keyword actions, regardless of which action the record holds.</summary>
internal sealed class KeywordActionRow : TriggerInstructionRow
{
    internal override string Id => "keyword-action";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.KeywordAction),
        KeywordActionCase.All.Aggregate((InstructionHost)0, (hosts, action) => hosts | action.Hosts),
        [.. KeywordActionCase.All.Select(c => c.Prefix).OfType<string>().Distinct(StringComparer.Ordinal)])
    {
        AdditionalSuffixes = [.. KeywordActionCase.All.SelectMany(c => new[] { c.Suffix, c.CountedSuffix })
            .OfType<string>().Concat(KeywordActionCase.All.SelectMany(c => c.OtherReadEnds)).Distinct(StringComparer.Ordinal)],
        NumberedSuffixes = [.. KeywordActionCase.All.Select(c => c.NumberedSuffix).OfType<string>().Distinct(StringComparer.Ordinal)],
    };

    internal override bool Records(EffectDef effect) => effect is EffectDef.KeywordAction;
    internal override InstructionHost JoinedHosts { get; } =
        KeywordActionCase.All.Aggregate((InstructionHost)0, (hosts, action) => hosts | action.JoinedHosts);
    internal override IReadOnlyList<string> JoinedWords { get; } =
        [.. KeywordActionCase.All.Where(action => (action.JoinedHosts & InstructionHost.Activation) != 0)
            .Select(action => action.JoinedPrefix).OfType<string>().Distinct(StringComparer.Ordinal)];
    internal override bool Joins(EffectDef effect) => false;
    internal override bool MatchesJoined(EffectDef effect) => MatchesJoined(effect, JoinedHosts);
    internal override bool MatchesJoined(EffectDef effect, InstructionHost host) =>
        effect is EffectDef.KeywordAction action && KeywordActionCase.Of(action.Action) is { } row
        && (row.JoinedHosts & host) != 0 && row.Matches(action);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host)
    {
        if (grammar is not Grammar.Session session) return null;
        foreach (var action in KeywordActionCase.All)
            if ((action.JoinedHosts & host) != 0 && (InstructionRows.Starts(phrase.Text, action.JoinedPrefix)
                || InstructionRows.Ends(phrase.Text, action.JoinedSuffix, null)))
                return ReadExposed(phrase, session);

        return null;
    }

    internal override bool ReservesLegacyRecords => false;
    internal override bool Matches(EffectDef effect) => false;
    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.KeywordAction action && KeywordActionCase.Of(action.Action).OptionalQuestion is not null;
    internal override bool UsesControllerAlone(EffectDef effect) =>
        effect is EffectDef.KeywordAction action && KeywordActionCase.Of(action.Action).UsesControllerAlone;
    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.KeywordAction action && KeywordActionCase.Of(action.Action).Matches(action);

    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.KeywordAction action && (KeywordActionCase.Of(action.Action).Hosts & host) != 0
        && (host != InstructionHost.Spell || action.Subject is null or Affected.Target or Affected.Each);

    // CR 108.4, 702.29a: a source in hand or the graveyard was not a permanent this event can instruct.
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.KeywordAction { Subject: Affected.ThisObject }
        || trigger is not TriggerDef.SelfCycles && TriggerProduct.EventOf(trigger)?.FunctionsIn != ZoneType.Graveyard;

    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.KeywordAction action
        ? KeywordActionCase.Of(action.Action).Needs(action) : TriggerOffer.None;

    internal override TriggerOffer Needs(EffectDef effect, InstructionHost host) => host == InstructionHost.Trigger
        ? Needs(effect) : Needs(effect) & ~(TriggerOffer.NewToken | TriggerOffer.NoIncubator | TriggerOffer.Once);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.KeywordAction { Subject: Affected.Target subject } action
            ? (Several(targets, ZoneType.Battlefield) || targets is [{ Filter: DefendingPlayerPermanentSelector }])
                && targets[0] is { CountIsX: false, MaximumQuantity: null, EachOpponent: false } target
                && KeywordActionCase.Of(action.Action).TakesTarget(subject, target)
            : targets.Count == 0;

    internal override int? TargetSlot(EffectDef effect) => effect is EffectDef.KeywordAction { Subject: Affected.Target target }
        ? target.Slot : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        var start = session.Targets.Count;
        EffectDef.KeywordAction? found = null;
        IReadOnlyList<TargetSpec>? targets = null;
        foreach (var action in KeywordActionCase.All)
        {
            if (!InstructionRows.Starts(phrase.Text, action.Prefix)
                && !InstructionRows.Ends(phrase.Text, action.Suffix, action.NumberedSuffix)
                && !InstructionRows.Ends(phrase.Text, action.CountedSuffix, null)
                && !HasAdditionalEnding(phrase.Text, action.OtherReadEnds)) continue;
            var trial = Grammar.Engine.Start(phrase.Card);
            if (start > 0) trial.UseTargets(session.Targets);
            if (action.Read(phrase, trial) is not { } read || !action.Matches(read)) continue;
            if (found is not null) return null;
            found = read;
            targets = trial.Targets;
        }
        if (targets is not null)
            for (var i = start; i < targets.Count; i++) session.DeclareTarget(targets[i]);
        return found;
    }

    private static bool HasAdditionalEnding(string text, IReadOnlyList<string> ends)
    {
        foreach (var end in ends)
            if (text.EndsWith(end, StringComparison.Ordinal)) return true;
        return false;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => effect is EffectDef.KeywordAction action
        && KeywordActionCase.Of(action.Action) is { } row && row.Matches(action) ? row.Render(action, renderer) : null;
}
