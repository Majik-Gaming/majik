using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal static partial class OrderedSteps
{
    private const string TapVerb = "tap ";
    private const string UntapVerb = "untap ";
    private const string PutVerb = "put ";
    private const string On = " on ";
    private const string TurnEnd = " until end of turn";
    private const string LeadingTurnEnd = "until end of turn, ";
    private const string ActivationBan = "its activated abilities can't be activated";
    private const string ThisTurn = " this turn";
    private const string NextTurnBan = "until your next turn, it can't attack or block, and " + ActivationBan;

    private static bool IsPermanentBan(string words) => words.StartsWith(ActivationBan, StringComparison.Ordinal)
        || words == NextTurnBan;

    private static EffectDef.PermanentBan? ReadPermanentBan(string words, Affected who)
    {
        if (words == NextTurnBan) return new(who, EffectDef.PermanentBan.Detained, DurationDef.UntilYourNextTurn);
        var exceptMana = words.EndsWith(CannotActivateFamily.ManaException, StringComparison.Ordinal);
        if (exceptMana) words = words[..^CannotActivateFamily.ManaException.Length];
        var rules = Seq.Of<RuleChange>(new RuleChange.CantActivate(exceptMana));
        return words switch
        {
            ActivationBan => new(who, rules, DurationDef.Indefinite),
            ActivationBan + ThisTurn => new(who, rules, DurationDef.UntilEndOfTurn),
            _ => null,
        };
    }

    internal static string? PermanentBanWords(EffectDef.PermanentBan ban)
    {
        if (ban.Duration == DurationDef.UntilYourNextTurn && ban.Rules.Equals(EffectDef.PermanentBan.Detained)) return NextTurnBan;
        return ban.Rules is [RuleChange.CantActivate(var exceptMana)]
            && (ban.Duration == DurationDef.Indefinite || ban.Duration == DurationDef.UntilEndOfTurn)
            ? ActivationBan + (ban.Duration == DurationDef.UntilEndOfTurn ? ThisTurn : "")
                + (exceptMana ? CannotActivateFamily.ManaException : "") : null;
    }

    // Only ordered steps with printed continuation words ask the extra readers.
    internal static bool HasPermanentRider(ReadOnlySpan<char> words) =>
        words.Contains(ActivationBan, StringComparison.OrdinalIgnoreCase)
        || words.Contains(" it", StringComparison.OrdinalIgnoreCase)
        || words.Contains(" that creature", StringComparison.OrdinalIgnoreCase)
        || words.Contains(" that permanent", StringComparison.OrdinalIgnoreCase)
        || words.Contains(" that artifact", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPermanentRider(EffectDef.StepSubject subject) =>
        subject is EffectDef.StepSubject.It or EffectDef.StepSubject.ThatCreature or EffectDef.StepSubject.ThatPermanent or EffectDef.StepSubject.ThatArtifact
            or EffectDef.StepSubject.EachOfThoseCreatures;

    internal static bool HasPermanentRider(EffectDef.Instructions steps)
    {
        for (var i = 0; i < steps.Subjects.Count; i++)
            if (IsPermanentRider(steps.Subjects[i]) || IsGroupRider(steps.Subjects[i])) return true;
        return false;
    }

    internal static Affected? ChangedPermanent(EffectDef step) => step.PermanentForFollowingStep()
        ?? (step is EffectDef.DelayedObjectAction { Subjects: [var first, ..] } ? first
            : step is EffectDef.RestrictCombat { Restrictions: [CombatRestriction.CannotBeBlocked] } restrict ? restrict.Who
            : step is not (EffectDef.WhereX or EffectDef.Instructions) ? TurnChangeRows.Of(step)?.Who : null);

    /// <summary>What a bound instruction does to its one permanent when nothing of it outlasts the turn: pumps and grants,
    /// with a tap or an untap beside them (CR 514.2). Null when a step is anything else.</summary>
    internal static TurnChange? TurnChangeOf(EffectDef? effect)
    {
        if (effect is not EffectDef.Instructions joined || !HasPermanentRider(joined)) return null;
        TurnChange? whole = null;
        bool? tapped = null;
        var aimed = ChangedPermanent(joined.Steps[0]) is Affected.Target;
        foreach (var step in joined.Steps)
        {
            if (ChangedPermanent(step) is not { } who || who is Affected.Target != aimed) return null;
            if (step is EffectDef.Tap or EffectDef.Untap)
            {
                tapped = step is EffectDef.Tap;
                continue;
            }
            if (TurnChangeRows.Of(step) is not { Amount: null } change) return null;
            whole = whole is null ? change : whole with
            {
                Power = whole.Power + change.Power,
                Toughness = whole.Toughness + change.Toughness,
                Keywords = [.. whole.Keywords, .. change.Keywords],
            };
        }
        return whole is null ? null : whole with { LeavesTapped = tapped };
    }

    private static bool PreservesPermanent(EffectDef step) => step is EffectDef.Draw
        or EffectDef.GainLife { Who: null or Drawers.You } or EffectDef.LoseLife { Who: LifeLosers.You };

    internal static bool IsSinglePermanent(TargetSpec spec) => spec is
    {
        Min: 0 or 1, Max: 1, CountIsX: false, MaximumQuantity: null,
        Filter: ZoneSelector { Zone: ZoneType.Battlefield } or AnnouncedXSelector { Basis: ZoneSelector { Zone: ZoneType.Battlefield } },
        Rules: { ControlledByRequest: null, DistinctFromRequest: null },
    };

    private static bool HasType(ObjectFilter filter, CardType type) => filter switch
    {
        ObjectFilter.HasCardType term => term.Type == type,
        ObjectFilter.And and => HasType(and.A, type) || HasType(and.B, type),
        ObjectFilter.Or or => HasType(or.A, type) && HasType(or.B, type),
        _ => false,
    };

    private static bool IsOnePermanent(IReadOnlyList<TargetSpec> targets, EffectDef.StepSubject word)
    {
        if (targets is not [var only] || !IsSinglePermanent(only)) return false;
        var zone = only.Filter is AnnouncedXSelector comparison ? comparison.Basis : only.Filter;
        return word switch
        {
            EffectDef.StepSubject.ThatCreature => HasType(((ZoneSelector)zone).Filter, CardType.Creature),
            EffectDef.StepSubject.ThatArtifact => HasType(((ZoneSelector)zone).Filter, CardType.Artifact),
            _ => true,
        };
    }

    // The declaration belongs to the first instruction. Each rider reuses that slot, including an empty optional slot.
    internal static bool PermanentLayoutFits(EffectDef.Instructions joined, IReadOnlyList<TargetSpec> targets,
        Func<EffectDef, bool> joins)
    {
        if (joined.Subjects.Any(IsGroupRider)) return GroupLayoutFits(joined, targets, joins);
        if (joined.Steps is [EffectDef.RestrictCombat { Who: Affected.AttachedHost host },
            EffectDef.DelayedObjectAction { Action: TokenFateAction.Sacrifice, Timing: TokenFateTiming.NextEndStep,
                Subjects: [Affected.AttachedHost same] }] && host == same)
            return targets.Count == 0 && joined.Subjects is [EffectDef.StepSubject.Usual, EffectDef.StepSubject.It];

        var aimed = false;
        for (var i = 0; i < joined.Steps.Count; i++)
        {
            var step = joined.Steps[i];
            var subject = joined.Subjects[i];
            var who = ChangedPermanent(step);
            if (who is Affected.Target { Slot: 0, Distributive: false, JoinedSource: null })
            {
                if (aimed != IsPermanentRider(subject) || !IsOnePermanent(targets, subject)) return false;
                aimed = true;
            }
            else if (who is not Affected.ThisObject && (!PreservesPermanent(step) || !joins(step))) return false;
        }
        return targets.Count == (aimed ? 1 : 0);
    }

    private static string? TapOrUntapVerb(string words) =>
        words.StartsWith(TapVerb, StringComparison.Ordinal) ? TapVerb
        : words.StartsWith(UntapVerb, StringComparison.Ordinal) ? UntapVerb
        : words.StartsWith(TapOrUntapEffectFamily.Verb, StringComparison.Ordinal) ? TapOrUntapEffectFamily.Verb : null;

    private static EffectDef TapOrUntap(string verb, Affected who) =>
        verb switch
        {
            TapVerb => new EffectDef.Tap(who),
            UntapVerb => new EffectDef.Untap(who),
            _ => new EffectDef.TapOrUntap(who),
        };

    /// <summary>A fixed change can establish a single permanent as the subject of what follows (CR 608.2c).
    /// Read in isolation first, so a group or another zone leaves the declaration list untouched.</summary>
    private static EffectDef? ReadPermanentOpening(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text;
        var verb = TapOrUntapVerb(words);
        if (verb is null && !words.StartsWith(PutVerb, StringComparison.Ordinal)
            && !words.EndsWith(TurnEnd, StringComparison.Ordinal)) return null;

        var apart = Grammar.Engine.Start(phrase.Card);
        var step = verb is not null ? ReadTapOrUntap(phrase, apart, verb)
            : words.StartsWith(PutVerb, StringComparison.Ordinal)
                ? apart.Read<EffectDef.PutCounters>(NodeKind.Effect, phrase)
                : TurnChangeRows.Read(phrase, apart);
        if (step is null) return null;
        var who = ChangedPermanent(step);
        if (who is Affected.ThisObject { PrintedReference: not (null or "it") } && apart.Targets.Count == 0)
            return step;
        if (who is not Affected.Target { Slot: 0, Distributive: false } || grammar.Targets.Count != 0
            || apart.Targets is not [var target] || !IsSinglePermanent(target)) return null;
        grammar.DeclareTarget(target);
        return step;
    }

    private static EffectDef? ReadTapOrUntap(Phrase phrase, IGrammar grammar, string verb)
    {
        if (verb == TapOrUntapEffectFamily.Verb) return grammar.Read<EffectDef.TapOrUntap>(NodeKind.Effect, phrase);
        var words = phrase.Text[verb.Length..];
        var who = (Affected?)TapWords.ReadSource(phrase, verb, grammar)
            ?? RemovalPhrase.Read(phrase, words, grammar);
        return who is null ? null : TapOrUntap(verb, who);
    }

    private static EffectDef.StepSubject? Pronoun(string piece)
    {
        if (IsPermanentBan(piece) || piece.Contains(" able to block it this ", StringComparison.Ordinal)
            && piece.EndsWith(" do so", StringComparison.Ordinal)) return EffectDef.StepSubject.It;
        if (piece.EndsWith(" if able", StringComparison.Ordinal))
        {
            if (piece.StartsWith("it attacks ", StringComparison.Ordinal)) return EffectDef.StepSubject.It;
            if (piece.StartsWith("that creature attacks ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatCreature;
        }
        if (DamageMatchPhrase.SharedReference(piece) is { } shield) return shield;
        if (CreateRoleRow.EarlierHost(piece) is { } host) return host;
        if (TokenFateWords.TryReadInstruction(piece, out _, out _, out _, out var fateSubject, out _))
        {
            if (fateSubject is "it" || fateSubject.StartsWith("it and ", StringComparison.Ordinal)) return EffectDef.StepSubject.It;
            if (fateSubject is "that creature") return EffectDef.StepSubject.ThatCreature;
        }
        const string leading = "until end of turn, ";
        var hasLeading = piece.StartsWith(leading, StringComparison.Ordinal);
        var subject = hasLeading ? piece.AsSpan(leading.Length) : piece.AsSpan();
        if (hasLeading || piece.EndsWith(TurnEnd, StringComparison.Ordinal))
        {
            if (subject.StartsWith("it ", StringComparison.Ordinal)) return EffectDef.StepSubject.It;
            if (subject.StartsWith("that creature ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatCreature;
            if (subject.StartsWith("that permanent ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatPermanent;
            if (subject.StartsWith("that artifact ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatArtifact;
        }
        var gain = piece.StartsWith(GainControlRow.YouPrefix, StringComparison.Ordinal)
            ? GainControlRow.YouPrefix : GainControlRow.Prefix;
        if (piece.StartsWith(gain, StringComparison.Ordinal))
        {
            var affected = piece[gain.Length..];
            if (affected == "it" || affected.StartsWith("it ", StringComparison.Ordinal)) return EffectDef.StepSubject.It;
            if (affected == "that creature" || affected.StartsWith("that creature ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatCreature;
            if (affected == "that permanent" || affected.StartsWith("that permanent ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatPermanent;
            if (affected == "that artifact" || affected.StartsWith("that artifact ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatArtifact;
        }
        if (piece.StartsWith(LeadingTurnEnd, StringComparison.Ordinal)
            && piece.Contains(" base power ", StringComparison.Ordinal))
        {
            var clause = piece.AsSpan(LeadingTurnEnd.Length);
            if (clause.StartsWith("it ", StringComparison.Ordinal)) return EffectDef.StepSubject.It;
            if (clause.StartsWith("that creature ", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatCreature;
        }

        if (TapOrUntapVerb(piece) is null && !piece.StartsWith(PutVerb, StringComparison.Ordinal)
            && !piece.StartsWith(GoadKeywordCase.Word, StringComparison.Ordinal)
            && !piece.StartsWith(SuspectKeywordCase.Word, StringComparison.Ordinal)) return null;
        if (piece.EndsWith(" it", StringComparison.Ordinal)) return EffectDef.StepSubject.It;
        if (piece.EndsWith(" that creature", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatCreature;
        if (piece.EndsWith(" that permanent", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatPermanent;
        if (piece.EndsWith(" that artifact", StringComparison.Ordinal)) return EffectDef.StepSubject.ThatArtifact;
        return null;
    }

    private static EffectDef? AboutPermanent(Phrase phrase, IStepReader reader, Affected who, EffectDef.StepSubject pronoun)
    {
        var words = phrase.Text;
        if (pronoun == EffectDef.StepSubject.It && IsPermanentBan(words)) return ReadPermanentBan(words, who);
        var name = PronounWords(pronoun);
        if (words.StartsWith(GainControlRow.Prefix, StringComparison.Ordinal)
            || words.StartsWith(GainControlRow.YouPrefix, StringComparison.Ordinal))
            return reader.ReadsEarlierControlTarget
                ? GainControlRow.ReadControl(phrase, Grammar.Engine.Start(phrase.Card), who, name)
                : null;
        if (DelayedObjectActionRow.ReadInstruction(phrase, Grammar.Engine.Start(phrase.Card), who, name) is { } delayed)
            return delayed;
        if (CreateRoleRow.OnEarlierHost(words, name, who) is { } role) return role;
        if (DeclarationRequirementRow.AboutEarlier(phrase, who, name) is { } duty) return duty;
        if (words == GoadKeywordCase.Word + name) return GoadKeywordCase.For(who);
        if (words == SuspectKeywordCase.Word + name) return new EffectDef.KeywordAction(new KeywordActionKind.Suspect(), who);
        if (DamageMatchPhrase.SharedReference(words) == pronoun)
        {
            var shield = Grammar.Engine.Start(phrase.Card);
            if (who is Affected.Target) shield.UseTargets([TargetSpec.Creature()]);
            return DamageMatchPhrase.Read(phrase with { AsStep = true, Referent = who is Affected.ThisObject
                    ? Referent.Source : Referent.None }, shield) is { } read
                ? new EffectDef.PreventAllDamageThisTurn(read.Match, read.Wording) : null;
        }
        if (TapOrUntapVerb(words) is { } verb && words.AsSpan(verb.Length).SequenceEqual(name))
            return TapOrUntap(verb, who);
        if (words.StartsWith(PutVerb, StringComparison.Ordinal)
            && words.IndexOf(On, StringComparison.Ordinal) is var on and > 4
            && words.AsSpan(on + On.Length).SequenceEqual(name)
            && PutCountersEffectFamily.ReadCounter(words[PutVerb.Length..on], onSource: false, bounded: true) is { } counter)
            return new EffectDef.PutCounters(who, counter.Counter, counter.Count);

        var offset = words.StartsWith(LeadingTurnEnd, StringComparison.Ordinal) ? LeadingTurnEnd.Length : 0;
        if (!words.AsSpan(offset).StartsWith(name + " ", StringComparison.Ordinal)) return null;
        var apart = Grammar.Engine.Start(phrase.Card);
        var named = phrase with { Text = words[..offset] + TargetCreature + words[(offset + name.Length)..], AsStep = true };
        if (reader.ReadChange(named, apart) is not { } change || apart.Targets is not [_]) return null;
        return who is Affected.Target { Slot: 0 } ? change
            : who is Affected.Target target ? change.OfEarlierTarget(target.Slot) : change.ChangeAbout(who);
    }

    private static string? RenderPermanentStep(EffectDef step, IRenderer renderer, EffectDef.StepSubject subject)
    {
        if (IsPermanentRider(subject) && step is EffectDef.DelayedObjectAction delay)
            return DelayedObjectActionRow.Print(delay, renderer, PronounWords(subject));
        if (IsPermanentRider(subject) && step is EffectDef.PreventAllDamageThisTurn shield)
            return DamageMatchPhrase.Print(shield.Damage, shield.Wording, renderer);
        if (IsPermanentRider(subject) && step is EffectDef.BecomeForm { SaysBaseSize: true } form)
            return BecomeFormRow.ModernWords(form, renderer, PronounWords(subject));
        if (ChangedPermanent(step) is not { } who) return null;
        var rider = IsPermanentRider(subject);
        if (!rider && step is not (EffectDef.Tap or EffectDef.Untap or EffectDef.TapOrUntap)) return null;
        var name = rider ? PronounWords(subject)
            : who is Affected.Target target ? renderer.Target(target.Slot).Description
            : who is Affected.ThisObject self ? self.PrintedReference : null;
        if (name is null) return null;
        if (rider && step is EffectDef.GainControl control) return GainControlRow.Print(control, name, renderer);
        if (rider && who is Affected.Target targetSlot && renderer.Target(targetSlot.Slot).Description is { } targetName
            && (TurnChangeRows.DurationFirst(step) || TurnChangeRows.Of(step, anySlot: true) is { Quoted: not null })
            && (TurnChangeRows.RenderWithLeadingDuration(step, renderer) ?? renderer.Render(NodeKind.Effect, step)) is { } change)
            return change.Replace(targetName, name, StringComparison.OrdinalIgnoreCase);
        return step.PermanentStepWords(name, rider);
    }
}
