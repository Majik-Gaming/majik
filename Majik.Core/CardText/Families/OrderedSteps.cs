using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The one reader and renderer of a line of two or more instructions, "you draw two cards and lose 2 life", "target player
/// loses 3 life and you gain 3 life" (CR 608.2c): an <see cref="EffectDef.Instructions"/>.
/// Each instruction is read by its own family; this finds where one ends and the next begins, and the words between. A
/// phrase that one family reads whole is never divided, and a phrase that divides two ways is a conflict.
/// </summary>
internal static partial class OrderedSteps
{
    public const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350919663";

    private const int MostJoins = 6;
    private const string YouDraw = "you draw ";
    private const string You = "you ";
    private const string TargetPlayer = "target player";
    private const string ThatPlayer = "that player ";
    private const string EachPlayer = "each player ";
    private const string EachOpponent = "each opponent ";
    private const string EachOtherPlayer = "each other player ";
    private const string TargetCreature = "target creature";

    // The longer joiner first where one starts another.
    [GeneratedRegex(@"\. Then |\. |, then |, and |, | and |(?<="") (?=[A-Z])")]
    private static partial Regex Joiners();

    [GeneratedRegex(@"\b(?:it|its)\b")]
    private static partial Regex It();

    /// <summary>Whether an instruction may be a step: it reads nothing an earlier step did, and there are games for it.
    /// A new one is not joinable until it is on this list with a game.</summary>
    internal static bool Independent(EffectDef effect) => effect is
        EffectDef.Draw { Count: QuantityDef.Fixed }
        or EffectDef.Draw { Count: QuantityDef.InView { CountsNamedGraveyardCards: true } }
        or EffectDef.GainLife { Amount: QuantityDef.Fixed }
        or EffectDef.LoseLife { Amount: QuantityDef.Fixed, Who: not LifeLosers.ThatPlayer }
        or EffectDef.Discard
        or EffectDef.Mill { Count: QuantityDef.Fixed }
        or EffectDef.LibraryLook { Count: QuantityDef.Fixed }
        or EffectDef.PutOwnedCommander { HasteAndReturn: false }
        or EffectDef.UntapChosen
        or EffectDef.DoubleCounters
        or EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed }
        or EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed, Abilities: [] or [QuotedAbilityDef] }
        or EffectDef.MayPutFromHand
            { MaximumCount: null, StampsEntry: false, EntersTappedAndAttacking: false, AdditionalCounters.Count: 0, HasteDuration: null };

    private static readonly EffectDef.StepJoin[] Joins = Enum.GetValues<EffectDef.StepJoin>();

    private static string Words(EffectDef.StepJoin join) => join switch
    {
        EffectDef.StepJoin.And => " and ",
        EffectDef.StepJoin.CommaThen => ", then ",
        EffectDef.StepJoin.Sentence => ". ",
        EffectDef.StepJoin.SentenceThen => ". Then ",
        EffectDef.StepJoin.Comma => ", ",
        EffectDef.StepJoin.CommaAnd => ", and ",
        EffectDef.StepJoin.Paragraph => "\n",
        _ => throw new ArgumentOutOfRangeException(nameof(join), join, null),
    };

    private static EffectDef.StepJoin JoinOf(ReadOnlySpan<char> words)
    {
        // The quote owns its final stop, so a join after it is just the following space.
        if (words.SequenceEqual(" ")) return EffectDef.StepJoin.Sentence;
        foreach (var join in Joins)
            if (words.SequenceEqual(Words(join))) return join;
        throw new ArgumentOutOfRangeException(nameof(words));
    }

    /// <summary>The instructions of <paramref name="phrase"/>, a sentence or sentences without the last period and with a
    /// lower case first letter, their targets declared in <paramref name="grammar"/> in printed order (CR 601.2c); null
    /// when it is not wholly two or more of them. A frame of any kind calls it with its own phrase, whose card and referent
    /// each instruction is read with, and prints the result with <see cref="Render"/>.</summary>
    internal static EffectDef.Instructions? Read(Phrase phrase, IGrammar grammar) => Read(phrase, grammar, Independent);

    /// <summary>As above, for a frame with games for other steps than <see cref="Independent"/>'s: <paramref name="joins"/>
    /// says which.</summary>
    internal static EffectDef.Instructions? Read(Phrase phrase, IGrammar grammar, Func<EffectDef, bool> joins) =>
        Read(phrase, grammar, new GrammarStepReader(joins));

    /// <summary>As above, each step read by <paramref name="reader"/>.</summary>
    internal static EffectDef.Instructions? Read(Phrase phrase, IGrammar grammar, IStepReader reader)
    {
        var (text, card) = (phrase.Text, phrase.Card);
        if (text.Contains('(', StringComparison.Ordinal)) return null;
        var hasQuote = text.Contains('"', StringComparison.Ordinal);
        var sharesPlayerGroups = reader.ReadsEarlierPlayers && text.Contains("discard", StringComparison.OrdinalIgnoreCase);
        List<(int Index, int Length, EffectDef.StepJoin Join)>? cuts = null;
        foreach (var cut in Joiners().EnumerateMatches(text))
        {
            if (hasQuote && !OutsideQuote(text, cut.Index)) continue;
            if (cuts?.Count == MostJoins) return null;
            (cuts ??= new(MostJoins)).Add((cut.Index, cut.Length, JoinOf(text.AsSpan(cut.Index, cut.Length))));
        }
        if (cuts is null) return null;

        // Piece i..j runs from the cut before it (i - 1) to the cut j: cut cuts.Count is the end of the text.
        string Piece(int i, int j)
        {
            var from = i == 0 ? 0 : cuts[i - 1].Index + cuts[i - 1].Length;
            var piece = text[from..(j == cuts.Count ? text.Length : cuts[j].Index)];
            if (i == 0 || cuts[i - 1].Join != EffectDef.StepJoin.Sentence) return piece;
            // A new sentence starts with a capital; a piece that does not is no sentence.
            if (piece.Length == 0 || !char.IsUpper(piece[0])) return "";
            var noun = piece.AsSpan(0, piece.IndexOf(' ') is var space and >= 0 ? space : piece.Length);
            return piece.Contains(" you control ", StringComparison.Ordinal)
                && (AffectedGroupFamily.PermanentSubtype(noun.ToString()) is not null
                    || AffectedGroupFamily.SubtypeByPlural(noun.ToString()) is not null) ? piece : SliceInfo.Lower(piece);
        }

        var readsPermanents = reader.ReadsEarlierTargets
            && (HasPermanentRider(text) || DamageMatchPhrase.ShieldsThoseCreatures(text)
                || reader.ReadsEarlierControlTarget && HasGroupRider(text));
        var found = new List<List<(int From, int To)>>(2);
        var chosen = new List<(int From, int To)>();
        // A piece is probed once, in a session of its own, so a failed division declares no target.
        var probes = cuts.Count == 1 ? null : new Dictionary<(int, int, Subject, Referent), EffectDef?>();
        // CR 608.2c. A later step's "it" is what the steps before it say (Antecedent), not what the event says.
        Phrase WordsOf(int start, int end, Referent it)
        {
            var words = phrase with { Text = Piece(start, end) };
            return it == phrase.Referent || !It().IsMatch(words.Text) ? words
                : words with { Referent = it == Referent.Source ? it : Referent.None };
        }

        void Divide(int start, EffectDef? previous, Referent it, Subject subject)
        {
            // The whole phrase is no first step: a line of one instruction is not divided.
            var last = start == 0 ? cuts.Count - 1 : cuts.Count;
            for (var end = start; end <= last && found.Count < 2; end++)
            {
                var words = WordsOf(start, end, it);
                if (end < cuts.Count && WholeHandRedrawPhrase.Starts(words.Text)
                    && WholeHandRedrawPhrase.Read(WordsOf(start, end + 1, it), Grammar.Engine.Start(card)) is not null)
                    continue;
                // Only words about an earlier target read differently after another one, so only they are probed again.
                var asked = (readsPermanents
                    && (Pronoun(words.Text) is not null || HasGroupRider(words.Text)
                        || DeclarationRequirementRow.BlocksEarlierCreature(words.Text))
                    || reader.ReadsEarlierPlayers && (StartsWithABareVerb(words.Text) || DiscardForSameTarget(words.Text))
                    || DamageMatchPhrase.NamesThoseCreatures(words.Text))
                    ? subject : subject with { Player = null, Permanent = null, Source = false, LegacySource = false, Returned = false,
                        PermanentGroup = null, PlayerGroup = null };
                var key = (start, end, asked, words.Referent);
                if (probes is null || !probes.TryGetValue(key, out var probe))
                {
                    probe = ReadStep(words, Grammar.Engine.Start(card), asked, reader,
                        AllowsConditional(start, end), readsPermanents, CanShareSubject(start))?.Step;
                    if (probes is not null) probes[key] = probe;
                }
                if (probe is null || probe is EffectDef.Conditional { Condition: ConditionDef.CountersPutThisWay count }
                    && !count.Follows(previous)) continue;
                chosen.Add((start, end));
                if (end == cuts.Count) found.Add([.. chosen]);
                else Divide(end + 1, probe, Antecedent(probe, it), subject.After(probe, readsPermanents, reader.ReadsReturnedCreature, sharesPlayerGroups));
                chosen.RemoveAt(chosen.Count - 1);
            }
        }
        Divide(0, null, phrase.Referent, default);
        // What one family reads whole is asked only of a phrase that divides: most do not.
        if (found.Count == 0 || Grammar.Engine.Start(card).Read<EffectDef>(NodeKind.Effect, phrase) is not null) return null;
        if (found.Count > 1) throw new Grammar.ConflictException(text, ["effect.sequence", "effect.sequence"]);

        var steps = new List<EffectDef>();
        var subjects = new List<EffectDef.StepSubject>();
        var between = new List<EffectDef.StepJoin>();
        var earlier = default(Subject);
        var named = phrase.Referent;
        foreach (var (from, to) in found[0])
        {
            var said = WordsOf(from, to, named);
            var targetStart = grammar.Targets.Count;
            if (ReadStep(said, grammar, earlier, reader, AllowsConditional(from, to), readsPermanents, CanShareSubject(from)) is not { } read)
                return null;
            if (!JoinedTargets.BindOther(grammar, targetStart)) return null;
            // A pronoun does not declare a target. The target on the whole line must still be singular (CR 608.2c).
            if (IsPermanentRider(read.Subject) && earlier.Permanent is not null
                && !(read.Subject != EffectDef.StepSubject.EachOfThoseCreatures && IsOnePermanent(grammar.Targets, read.Subject))
                && !FitsRoleRider(earlier, read, grammar.Targets)) return null;
            var subject = read.Subject;
            if (from > 0)
            {
                var join = cuts[from - 1].Join;
                between.Add(join);
                // The same group printed again is gathered afresh, even when joined with "and" (CR 611.2c).
                if (join is EffectDef.StepJoin.And or EffectDef.StepJoin.Comma or EffectDef.StepJoin.CommaAnd or EffectDef.StepJoin.CommaThen
                    && subject == EffectDef.StepSubject.Usual
                    && TurnChangeRows.Of(read.Step)?.Who is Affected.Each group
                    && TurnChangeRows.Of(steps[^1])?.Who == group)
                    subject = EffectDef.StepSubject.ExplicitGroup;
            }
            steps.Add(read.Step);
            subjects.Add(subject);
            earlier = earlier.After(read.Step, readsPermanents, reader.ReadsReturnedCreature, sharesPlayerGroups);
            named = Antecedent(read.Step, named);
        }

        return new EffectDef.Instructions(new Seq<EffectDef>(steps))
        {
            Joins = new Seq<EffectDef.StepJoin>(between),
            Subjects = subjects.All(subject => subject == EffectDef.StepSubject.Usual)
                ? default : new Seq<EffectDef.StepSubject>(subjects),
        };

        bool CanShareSubject(int start) => start > 0 && cuts[start - 1].Join is
            EffectDef.StepJoin.And or EffectDef.StepJoin.Comma or EffectDef.StepJoin.CommaAnd or EffectDef.StepJoin.CommaThen;

        // A conditional governs the rest of its sentence. Splitting at an inner comma or "and" could
        // otherwise make its last clause unconditional (CR 608.2c).
        bool AllowsConditional(int start, int end) => start > 0
            && text[cuts[start - 1].Index] == '.'
            && (end == cuts.Count || text[cuts[end].Index] == '.');
    }

    private static bool FitsRoleRider(Subject earlier, (EffectDef Step, EffectDef.StepSubject Subject) read,
        IReadOnlyList<TargetSpec> targets) => read is
        { Step: EffectDef.CreateRole, Subject: EffectDef.StepSubject.It } && earlier.Returned
            && targets is [{ Min: 1, Max: 1 }]
        || read is { Step: EffectDef.CreateRole { Host: Affected.Target { Distributive: true } },
                Subject: EffectDef.StepSubject.EachOfThoseCreatures }
            && targets is [{ Min: 1, Max: 2, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield, Filter: var filter } }]
            && HasType(filter, CardType.Creature);

    // The words after the target phrase that a step begins with.
    private static string WithoutTarget(string words, IRenderer renderer, int slot)
    {
        var named = renderer.Target(slot).Description + " ";
        return words.StartsWith(named, StringComparison.Ordinal) ? words[named.Length..]
            : throw new InvalidOperationException("This instruction does not begin with its target.");
    }

    private static bool OutsideQuote(string text, int index)
    {
        var outside = true;
        for (var i = 0; i < index; i++)
            if (text[i] == '"') outside = !outside;
        return outside;
    }

    /// <summary>What "it" means after <paramref name="step"/> (CR 608.2c): the one object the step changed, or what it meant
    /// before a step that names no object. A target, a group, a card in a hand or library, or a new token gives no safe reading.</summary>
    internal static Referent Antecedent(EffectDef step, Referent before) => step is EffectDef.Draw or EffectDef.PlayersDraw
        or EffectDef.GainLife or EffectDef.LoseLife or EffectDef.LibraryLook ? before : step.NextReferent;

    // "You" does it: a following bare verb has the same subject.
    private static bool IsYours(EffectDef step) =>
        step is EffectDef.Draw or EffectDef.GainLife or EffectDef.LoseLife { Who: LifeLosers.You }
            or EffectDef.Discard or EffectDef.Mill { Who: Drawers.You } or EffectDef.LibraryLook
            or EffectDef.CreatePredefinedTokens or EffectDef.CreateCreatureTokens;

    /// <summary>Whom a later step without words of its own for it is about (CR 608.2c): "you", the player of a target slot
    /// for a bare verb, and the permanent of a target slot for "it" and "that creature".</summary>
    private readonly record struct Subject(bool You, int? Player, int? Permanent, bool Source, bool LegacySource, bool Returned,
        Affected.AttachedHost? Host = null, Affected? PermanentGroup = null, string? PlayerGroup = null)
    {
        public Subject After(EffectDef step, bool readsPermanents, bool readsReturnedCreature, bool sharesPlayerGroups)
        {
            var player = step.TargetPlayerSlot;
            var carry = readsPermanents ? PreservesPermanent(step) : NamesNoObject(step);
            var change = readsPermanents ? ChangedPermanent(step) : null;
            var returned = readsReturnedCreature && step is EffectDef.ReturnFromGraveyard { To: ReturnTo.Battlefield, Who: Affected.Target };
            var permanent = step.ChangedTargetSlot ?? (change as Affected.Target)?.Slot
                ?? (readsPermanents && returned ? step.JoinedTargetSlot : carry ? Permanent : null);
            return new Subject(IsYours(step), player, permanent, change is Affected.ThisObject || carry && Source,
                step is EffectDef.PutCounters { Who: Affected.ThisObject } || carry && LegacySource, returned,
                step is EffectDef.RestrictCombat ? change as Affected.AttachedHost : null,
                GroupOf(change) ?? (carry ? PermanentGroup : null), sharesPlayerGroups ? GroupLead(step) : null);
        }
    }

    private static string? GroupLead(EffectDef step) => step.JoinedPlayerSubject switch
    {
        Drawers.Each { Group: DamagedPlayers.Each } => EachPlayer,
        Drawers.Each { Group: DamagedPlayers.Opponents } => EachOpponent,
        Drawers.EachOtherPlayer => EachOtherPlayer,
        _ => step is EffectDef.LoseLife { Who: LifeLosers.EachPlayer } ? EachPlayer
            : step is EffectDef.LoseLife { Who: LifeLosers.EachOpponent } ? EachOpponent : null,
    };

    /// <summary>Whether <paramref name="step"/> names no object, so that a later pronoun means what it meant before it.</summary>
    internal static bool NamesNoObject(EffectDef step) =>
        step is EffectDef.Draw or EffectDef.GainLife or EffectDef.LoseLife or EffectDef.LibraryLook;

    // A step printed after an earlier target's: it is read as a step about a target of its own, apart, so that none is
    // declared, and then given the earlier slot.
    private static EffectDef? About(Phrase phrase, string words, IStepReader reader, int slot)
    {
        var apart = Grammar.Engine.Start(phrase.Card);
        return reader.Read(phrase with { Text = words, AsStep = true }, apart)?.AboutTargetPlayer(slot);
    }

    private static (EffectDef Step, EffectDef.StepSubject Subject)? ReadStep(
        Phrase phrase, IGrammar grammar, Subject earlier, IStepReader reader, bool allowsConditional, bool readsPermanents, bool sharesSubject)
    {
        var piece = phrase.Text;
        if (readsPermanents && reader.ReadsEarlierControlTarget && earlier.PermanentGroup is { } permanentGroup
            && ReadGroupRider(phrase, reader, permanentGroup) is { } shared) return shared;
        if (readsPermanents && reader.ReadsEarlierControlTarget && ReadGroupOpening(phrase, grammar) is { } groupOpening)
            return (groupOpening, EffectDef.StepSubject.Usual);
        if (allowsConditional && piece.StartsWith("if ", StringComparison.Ordinal)
            && ConditionalStep.Read(phrase, grammar, reader) is { } conditional)
            return (conditional, EffectDef.StepSubject.Usual);
        if (readsPermanents && reader is SpellStepReader && earlier.Permanent is { } attacked && !earlier.Returned
            && DeclarationRequirementRow.BlocksEarlierCreature(piece))
            return DeclarationRequirementRow.ReadClause(phrase, grammar, new Affected.Target(attacked)) is { } pair
                ? (pair, EffectDef.StepSubject.Usual) : null;

        // CR 608.2c. "Those creatures" are the several targets of the instruction before. A piece read apart declared
        // none, so it is told there are several; the reading of the whole line asks the line's own target.
        if (earlier.Permanent is not null && grammar.Targets.Count == 0 && DamageMatchPhrase.NamesThoseCreatures(piece))
            grammar.DeclareTarget(TargetSpec.Creature() with { Min = 0, Max = int.MaxValue });
        if (readsPermanents && Pronoun(piece) is { } pronoun)
        {
            Affected? who = earlier.Permanent is { } slot ? new Affected.Target(slot)
                : pronoun != EffectDef.StepSubject.It ? null
                : earlier.Source ? new Affected.ThisObject("it") : earlier.Host;
            if (who is not null)
            {
                if (AboutPermanent(phrase, reader, who, pronoun) is not { } changed
                    || earlier.Returned && changed is not EffectDef.CreateRole
                    || who is Affected.AttachedHost && changed is not EffectDef.DelayedObjectAction
                        { Action: TokenFateAction.Sacrifice, Timing: TokenFateTiming.NextEndStep }) return null;
                var legacySource = who is Affected.ThisObject && earlier.LegacySource
                    && TurnChangeRows.Of(changed) is not null && reader.Joins(changed, grammar.Targets);
                return (changed, legacySource ? EffectDef.StepSubject.Usual : pronoun);
            }
        }
        if (readsPermanents && ReadPermanentOpening(phrase with { AsStep = true }, grammar) is { } opening)
            return (opening, EffectDef.StepSubject.Usual);
        var subject = EffectDef.StepSubject.Usual;
        if (piece.StartsWith(YouDraw, StringComparison.Ordinal))
            (piece, subject) = (piece[You.Length..], EffectDef.StepSubject.Named);
        else if (reader.ReadsEarlierPlayers && earlier.Player is { } player && DiscardForSameTarget(piece))
            return About(phrase, TargetPlayer + " " + piece[ThatPlayer.Length..], reader, player) is { } discard
                && reader.Joins(discard, grammar.Targets) ? (discard, EffectDef.StepSubject.ThatPlayer) : null;
        else if (reader.ReadsEarlierPlayers && earlier.Player is { } slot && StartsWithABareVerb(piece))
            return (sharesSubject || !piece.StartsWith("discards ", StringComparison.Ordinal))
                && About(phrase, TargetPlayer + " " + piece, reader, slot) is { } theirs
                && reader.Joins(theirs, grammar.Targets) ? (theirs, EffectDef.StepSubject.Shared) : null;
        else if (reader.ReadsEarlierPlayers && sharesSubject && earlier.PlayerGroup is { } group && StartsWithABareVerb(piece))
            (piece, subject) = (group + piece, EffectDef.StepSubject.Shared);
        else if (piece.StartsWith("lose ", StringComparison.Ordinal) || piece.StartsWith("gain ", StringComparison.Ordinal)
            && !piece.StartsWith(GainControlRow.Prefix, StringComparison.Ordinal))
        {
            if (!earlier.You) return null;
            (piece, subject) = (You + piece, EffectDef.StepSubject.Shared);
        }

        if (reader.Read(phrase with { Text = piece, AsStep = true }, grammar) is not { } step
            || !reader.Joins(step, grammar.Targets)) return null;
        return (step, subject);
    }

    private static bool DiscardForSameTarget(string piece) => piece.StartsWith("that player discards ", StringComparison.Ordinal);

    private static bool StartsWithABareVerb(string piece) => piece.StartsWith("loses ", StringComparison.Ordinal)
        || piece.StartsWith("gains ", StringComparison.Ordinal) || piece.StartsWith("draws ", StringComparison.Ordinal)
        || piece.StartsWith("mills ", StringComparison.Ordinal) || piece.StartsWith("discards ", StringComparison.Ordinal);

    private static string PronounWords(EffectDef.StepSubject pronoun) =>
        pronoun switch
        {
            EffectDef.StepSubject.It => "it",
            EffectDef.StepSubject.ThatPermanent => "that permanent",
            EffectDef.StepSubject.ThatArtifact => "that artifact",
            EffectDef.StepSubject.EachOfThoseCreatures => "each of those creatures",
            _ => "that creature",
        };

    /// <summary>The words of <paramref name="node"/> as <see cref="Read"/> takes them.</summary>
    internal static string Render(EffectDef.Instructions node, IRenderer renderer) =>
        Render(node, renderer, new GrammarStepReader(Independent))
            ?? throw new InvalidOperationException("A step has no words.");

    /// <summary>As above, each step printed by <paramref name="reader"/>; null when one of them has no words.</summary>
    internal static string? Render(EffectDef.Instructions node, IRenderer renderer, IStepReader reader)
    {
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < node.Steps.Count; i++)
        {
            var step = node.Steps[i];
            var subject = node.Subjects.Count == 0 ? EffectDef.StepSubject.Usual : node.Subjects[i];
            var written = node.Subjects.Count > 0
                ? RenderGroupStep(step, renderer, subject) ?? RenderPermanentStep(step, renderer, subject) : null;
            var printed = written ?? (step is EffectDef.Conditional conditional
                ? ConditionalStep.Render(conditional, renderer, reader) : reader.Render(step, renderer));
            if (printed is not { } words) return null;
            words = written is not null ? words : subject switch
            {
                EffectDef.StepSubject.Named => You + words,
                EffectDef.StepSubject.Shared when words.StartsWith(You, StringComparison.Ordinal) => words[You.Length..],
                EffectDef.StepSubject.Shared when step.TargetPlayerSlot is { } slot => WithoutTarget(words, renderer, slot),
                EffectDef.StepSubject.Shared when GroupLead(step) is { } group && words.StartsWith(group, StringComparison.Ordinal) => words[group.Length..],
                EffectDef.StepSubject.ThatPlayer when step.TargetPlayerSlot is { } slot => ThatPlayer + WithoutTarget(words, renderer, slot),
                EffectDef.StepSubject.It or EffectDef.StepSubject.ThatCreature or EffectDef.StepSubject.ThatPermanent
                    or EffectDef.StepSubject.ThatArtifact
                    when step.ChangedTargetSlot is { } slot =>
                    PronounWords(subject) + " " + WithoutTarget(words, renderer, slot),
                EffectDef.StepSubject.It when ChangedPermanent(step) is Affected.ThisObject => words,
                EffectDef.StepSubject.Usual or EffectDef.StepSubject.ExplicitGroup => words,
                _ => throw new InvalidOperationException("This instruction carries no subject."),
            };
            if (i > 0)
            {
                var join = Words(node.Joins[i - 1]);
                text.Append(text.Length > 0 && text[^1] == '"' && join.StartsWith('.') ? join[1..] : join);
            }
            text.Append(i > 0 && node.Joins[i - 1] == EffectDef.StepJoin.Sentence ? SliceInfo.Sentence(words) : words);
        }

        return text.ToString();
    }
}
