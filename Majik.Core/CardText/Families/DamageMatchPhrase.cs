using System.Globalization;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using static Majik.Core.CardText.DamageMatchWords;

namespace Majik.Core.CardText.Families;

/// <summary>The two ways the printed instruction names damage (CR 120.1, 615.1).</summary>
internal static class DamageMatchPhrase
{
    internal const string Prefix = "prevent all ";
    private const string Turn = " this turn";
    private const string Passive = "that would be dealt";
    private const string Active = " would deal";
    private const string Both = " to and dealt by ";
    private const string From = " by ";
    private const string To = " to ";
    private const string Except = " except combat damage that would be dealt by ";
    private const string OtherThan = "creatures other than ";
    private const string That = "that ";
    private const string Chosen = "source of your choice";
    private const string ThoseCreatures = "those creatures";

    internal static (DamageMatch Match, DamageWording Wording)? Read(Phrase phrase, IGrammar grammar, bool redirect = false)
    {
        var text = phrase.Text.TrimEnd('.');
        if (!text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        text = text[Prefix.Length..];
        var kind = text.StartsWith("combat damage ", StringComparison.Ordinal) ? DamageKind.Combat
            : text.StartsWith("noncombat damage ", StringComparison.Ordinal) ? DamageKind.Noncombat : DamageKind.Any;
        var lead = DamageWords(kind) + " ";
        if (!text.StartsWith(lead, StringComparison.Ordinal)) return null;
        var body = text[lead.Length..];

        var wording = DamageWordOrder.PassiveTurnLast;
        string? from = null, to = null;
        var either = false;
        if (body.StartsWith(Passive, StringComparison.Ordinal))
        {
            var tail = body[Passive.Length..];
            if (tail.StartsWith(Turn, StringComparison.Ordinal))
            {
                wording = DamageWordOrder.PassiveTurnFirst;
                tail = tail[Turn.Length..];
            }
            else if (tail.EndsWith(Turn, StringComparison.Ordinal))
                tail = tail[..^Turn.Length];
            else if (tail.IndexOf(Turn + From, StringComparison.Ordinal) is > 0 and var turn)
            {
                wording = DamageWordOrder.PassiveTurnBeforeSource;
                tail = tail.Remove(turn, Turn.Length);
            }
            else return null;

            if (tail.StartsWith(Except, StringComparison.Ordinal) && kind == DamageKind.Combat
                && wording == DamageWordOrder.PassiveTurnFirst)
            {
                wording = DamageWordOrder.Exception;
                from = tail[Except.Length..];
            }
            else if (tail.StartsWith(Both, StringComparison.Ordinal))
            {
                either = true;
                from = tail[Both.Length..];
                to = from;
            }
            else if (tail.StartsWith(From, StringComparison.Ordinal)) from = tail[From.Length..];
            else if (tail.StartsWith(To, StringComparison.Ordinal))
            {
                var by = tail.IndexOf(From, To.Length, StringComparison.Ordinal);
                to = by < 0 ? tail[To.Length..] : tail[To.Length..by];
                if (by >= 0) from = tail[(by + From.Length)..];
            }
            else if (tail.Length != 0) return null;
        }
        else
        {
            if (!body.EndsWith(Turn, StringComparison.Ordinal)) return null;
            body = body[..^Turn.Length];
            wording = body.StartsWith(That, StringComparison.Ordinal) ? DamageWordOrder.ActiveThat : DamageWordOrder.Active;
            if (wording == DamageWordOrder.ActiveThat) body = body[That.Length..];
            var verb = body.IndexOf(Active, StringComparison.Ordinal);
            if (verb <= 0) return null;
            from = body[..verb];
            var tail = body[(verb + Active.Length)..];
            if (tail.StartsWith(To, StringComparison.Ordinal)) to = tail[To.Length..];
            else if (tail.Length != 0) return null;
        }

        // The declaration order is the order in the sentence, including a recipient followed by a source.
        var sourceFirst = either || to is null || wording is DamageWordOrder.Active or DamageWordOrder.ActiveThat;
        var first = ReadEnd(sourceFirst ? from : to, phrase, grammar, sourceFirst, redirect);
        if (first is null) return null;
        var second = either ? first : ReadEnd(sourceFirst ? to : from, phrase, grammar, !sourceFirst, redirect);
        if (second is null || either && first.Value.Endpoint.Kind is not (DamageEndpointKind.Self or DamageEndpointKind.Target)) return null;
        var source = sourceFirst ? first.Value : second.Value;
        var recipient = sourceFirst ? second.Value : first.Value;
        var sourceEndpoint = source.Endpoint;
        if (wording == DamageWordOrder.Exception)
        {
            if (sourceEndpoint is not { Kind: DamageEndpointKind.Filtered, Filter: { } spared }) return null;
            sourceEndpoint = sourceEndpoint with { Filter = !spared };
        }
        return (new(sourceEndpoint, recipient.Endpoint, kind, either),
            new(wording, source.Form, recipient.Form));
    }

    private static (DamageEndpoint Endpoint, DamageEndWords Form)? ReadEnd(string? text, Phrase phrase, IGrammar grammar, bool source, bool redirect)
    {
        if (text is null) return (DamageEndpoint.Any, default);
        if (redirect && !source)
        {
            if (text is "this creature and/or you" or "you and/or this creature")
                return (new(DamageEndpointKind.YouAndSelf), text.StartsWith("you ", StringComparison.Ordinal) ? DamageEndWords.YouFirst : default);
            if (text is "enchanted creature" or "equipped creature" or "an opponent"
                || text is "you and other permanents you control" or "you and permanents you control" or "you and/or permanents you control")
                return (text switch
                {
                    "an opponent" => new(DamageEndpointKind.Opponent),
                    "enchanted creature" or "equipped creature" => new(DamageEndpointKind.Attached),
                    "you and other permanents you control" => new(DamageEndpointKind.YouAndFiltered, ObjectFilter.YouControl & ObjectFilter.Other),
                    _ => new(DamageEndpointKind.YouAndFiltered, ObjectFilter.YouControl),
                }, text switch
                {
                    "equipped creature" => DamageEndWords.Equipped,
                    "you and/or permanents you control" => DamageEndWords.AndOr,
                    _ => default,
                });
        }
        if (redirect && source && text == "an instant or sorcery spell")
            return (new(DamageEndpointKind.Spell, ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery)), default);
        if (SimpleEndpoint(text, source) is { } simple)
            return (simple, simple.Kind == DamageEndpointKind.Self ? DamageEndWords.ThisCreature : default);
        if (text == "it" && phrase.Referent is Referent.Source or Referent.DepartedSource)
            return (new(DamageEndpointKind.Self), DamageEndWords.It);
        if (phrase.AsStep && (text is "it" or "that creature") && grammar.Targets is [{ Max: 1 }])
            return (new(DamageEndpointKind.Target, Slot: 0), text == "it" ? DamageEndWords.It : DamageEndWords.ThatCreature);
        // CR 608.2c: the several creatures an earlier step chose.
        if (phrase.AsStep && text == ThoseCreatures && grammar.Targets is [{ Max: > 1 }])
            return (new(DamageEndpointKind.Target, Slot: 0), DamageEndWords.ThoseCreatures);
        if (source && text == "a " + Chosen) return (new(DamageEndpointKind.ChosenSource), default);
        if (source && text.StartsWith("a ", StringComparison.Ordinal) && text.EndsWith(" " + Chosen, StringComparison.Ordinal)
            && Color(text[2..^(Chosen.Length + 1)]) is { } chosen)
            return (new(DamageEndpointKind.ChosenSource, chosen), default);

        if (source && text == "creatures target opponent controls")
            return (new(DamageEndpointKind.FilteredByTargetController, ObjectFilter.Is(CardType.Creature),
                grammar.DeclareTarget(TargetSpec.Opponent())), default);

        var except = source && text.StartsWith(OtherThan, StringComparison.Ordinal);
        var aimed = except ? text[OtherThan.Length..] : text;
        if (aimed.StartsWith("x target ", StringComparison.Ordinal)) aimed = "X" + aimed[1..];
        var targets = phrase with { Text = aimed, ExactX = true };
        var spec = aimed.Contains("target ", StringComparison.Ordinal)
            ? grammar.Read<TargetSpec>(NodeKind.Filter, targets) ?? (source ? StackTargetPhrase.ReadSpell(aimed) : null)
            : aimed == "any target" && !source ? TargetSpec.AnyTarget() : null;
        if (spec is not null && (source || SourceDamagePhrase.MayBeAPlayer(spec)
            || spec.Filter is ZoneSelector { Zone: ZoneType.Battlefield }
                && spec.Description.Contains("creature", StringComparison.Ordinal)))
            return (new(except ? DamageEndpointKind.FilteredExceptTarget : DamageEndpointKind.Target,
                except ? ObjectFilter.Is(CardType.Creature) : null, grammar.DeclareTarget(spec)), default);

        if (source && text == "sources you don't control")
            return (new(DamageEndpointKind.Filtered, ObjectFilter.OpponentControls), DamageEndWords.Sources);
        if (source && SourceGroup(text) is { } sources) return sources;
        if (redirect && source && DamageMatchWords.Source(text) is { } known) return (known, default);
        var you = !source && text.StartsWith("you and ", StringComparison.Ordinal);
        var words = you ? text["you and ".Length..] : text;
        var filter = ReadGroup(words, phrase);
        return filter is null || source && !DamageMatch.SupportsSourceFilter(filter)
            ? null : (new(you ? DamageEndpointKind.YouAndFiltered : DamageEndpointKind.Filtered, filter), default);
    }

    private static (DamageEndpoint, DamageEndWords)? SourceGroup(string text)
    {
        foreach (var (join, form) in new[] { (" and/or ", DamageEndWords.SourceAndOr), (" and ", DamageEndWords.SourceAnd) })
        {
            var split = text.IndexOf(join, StringComparison.Ordinal);
            if (split < 0) continue;
            var left = text[..split];
            var right = text[(split + join.Length)..];
            if (!left.Contains(' ') && right.EndsWith(" sources", StringComparison.Ordinal)) left += " sources";
            if (SourceQuality(left) is { } a && SourceQuality(right) is { } b) return (new(DamageEndpointKind.Filtered, a | b), form);
            if (left.EndsWith(" creatures", StringComparison.Ordinal) && right.EndsWith(" creatures", StringComparison.Ordinal)
                && Color(left[..^" creatures".Length]) is { } first && Color(right[..^" creatures".Length]) is { } second)
                return (new(DamageEndpointKind.Filtered, ObjectFilter.Is(CardType.Creature) & (first | second)), DamageEndWords.CreatureAnd);
        }
        return SourceQuality(text) is { } quality ? (new(DamageEndpointKind.Filtered, quality), DamageEndWords.Sources) : null;
    }

    private static ObjectFilter? SourceQuality(string words) =>
        words.EndsWith(" sources", StringComparison.Ordinal) ? words[..^" sources".Length] switch
        {
            "colorless" => TargetPhraseFamily.Colorless,
            var term when term.StartsWith("non-", StringComparison.Ordinal)
                && PermanentNounFamily.ReadWords("a " + term[4..]) is ObjectFilter.HasCardSubtype subtype => !subtype,
            var term => Color(term),
        } : null;

    private static ObjectFilter? ReadGroup(string words, Phrase phrase)
    {
        if (words == "unblocked creatures") return ObjectFilter.Is(CardType.Creature) & ObjectFilter.Unblocked;
        foreach (var (clause, quality) in Qualifiers)
            if (words.EndsWith(clause, StringComparison.Ordinal)
                && AffectedGroupFamily.ReadSweepGroup("all " + words[..^clause.Length], phrase.Card) is { Filter: ZoneSelector basis })
                return basis.Filter & quality;
        if (AffectedGroupFamily.ReadSweepGroup("all " + words, phrase.Card) is { Filter: ZoneSelector group })
            return group.Filter;
        const string power = " with power ";
        var at = words.IndexOf(power, StringComparison.Ordinal);
        if (at < 0 || words[(at + power.Length)..].Split(' ') is not [var number, "or", "less" or "greater"]
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || AffectedGroupFamily.ReadSweepGroup("all " + words[..at], phrase.Card) is not { Filter: ZoneSelector body })
            return null;
        return body.Filter & new ObjectFilter.PowerCompared(value, words.EndsWith("greater", StringComparison.Ordinal));
    }

    private static readonly (string Clause, ObjectFilter Filter)[] Qualifiers =
    [
        (" with no +1/+1 counters on them", !ObjectFilter.HasCounters(CounterType.PlusOnePlusOne)),
        (" without trample", !ObjectFilter.HasKeyword("Trample")),
        (" without flying", !ObjectFilter.HasKeyword("Flying")),
        (" with flying", ObjectFilter.HasKeyword("Flying")),
    ];

    internal static string? Print(DamageMatch match, DamageWording words, IRenderer renderer)
    {
        var subject = PrintSubject(match, words, renderer);
        return subject is null ? null : Prefix + subject;
    }

    internal static string? PrintSubject(DamageMatch match, DamageWording words, IRenderer renderer,
        bool thisTurn = true, bool nextEvent = false, string? self = null)
    {
        var to = PrintEnd(match.To, words.To, renderer, self);
        var from = words.Order == DamageWordOrder.Exception && match.From.Filter is ObjectFilter.Not excluded
            ? PrintGroup(excluded.A) : PrintEnd(match.From, words.From, renderer, self);
        if (to is null || from is null) return null;
        var damage = DamageWords(match.Kind);
        var turn = thisTurn ? Turn : "";
        var passive = damage + (nextEvent ? " would be dealt" : " " + Passive);
        var recipient = to.Length == 0 ? "" : To + to;
        var source = from.Length == 0 ? "" : From + from;
        if (match.EitherEnd) (recipient, source) = (Both + from, "");
        return words.Order switch
        {
            DamageWordOrder.PassiveTurnFirst => passive + turn + recipient + source,
            DamageWordOrder.PassiveTurnBeforeSource => passive + recipient + turn + source,
            DamageWordOrder.PassiveTurnLast => passive + recipient + source + turn,
            DamageWordOrder.Exception when !nextEvent => passive + turn + Except + from,
            DamageWordOrder.Active or DamageWordOrder.ActiveThat =>
                (nextEvent ? "" : damage + " ") + (words.Order == DamageWordOrder.ActiveThat ? That : "")
                + from + Active + (nextEvent ? " " + damage : "") + recipient + turn,
            _ => null,
        };
    }

    private static string? PrintEnd(DamageEndpoint end, DamageEndWords form, IRenderer renderer, string? self) => end.Kind switch
    {
        DamageEndpointKind.Any => "",
        DamageEndpointKind.You => "you",
        DamageEndpointKind.Players => "players",
        DamageEndpointKind.Self => form == DamageEndWords.It ? "it" : self ?? "this creature",
        DamageEndpointKind.YouAndSelf => form == DamageEndWords.YouFirst ? $"you and/or {self ?? "this creature"}"
            : $"{self ?? "this creature"} and/or you",
        DamageEndpointKind.Attached => form == DamageEndWords.Equipped ? "equipped creature" : "enchanted creature",
        DamageEndpointKind.Opponent => "an opponent",
        DamageEndpointKind.Spell when end.Filter == (ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery)) =>
            "an instant or sorcery spell",
        DamageEndpointKind.Permanent => PrintGroup(end.Filter),
        DamageEndpointKind.YouAndFiltered when end.Filter == ObjectFilter.YouControl =>
            form == DamageEndWords.AndOr ? "you and/or permanents you control" : "you and permanents you control",
        DamageEndpointKind.YouAndFiltered when end.Filter == (ObjectFilter.YouControl & ObjectFilter.Other) =>
            "you and other permanents you control",
        DamageEndpointKind.Target when form == DamageEndWords.It => "it",
        DamageEndpointKind.Target when form == DamageEndWords.ThatCreature => "that creature",
        DamageEndpointKind.Target when form == DamageEndWords.ThoseCreatures => ThoseCreatures,
        DamageEndpointKind.Target => renderer.Target(end.Slot).Description,
        DamageEndpointKind.FilteredExceptTarget => OtherThan + renderer.Target(end.Slot).Description,
        DamageEndpointKind.FilteredByTargetController => "creatures " + renderer.Target(end.Slot).Description + " controls",
        DamageEndpointKind.ChosenSource => "a " + (end.Filter is ObjectFilter.HasColor c ? ColorWord(c) + " " : "") + Chosen,
        DamageEndpointKind.YouAndFiltered when PrintGroup(end.Filter) is { } group => "you and " + group,
        DamageEndpointKind.Filtered when form == DamageEndWords.Sources => PrintSource(end.Filter),
        DamageEndpointKind.Filtered when end.Filter is ObjectFilter.Or(var left, var right) && form == DamageEndWords.SourceAnd =>
            PrintSource(left) + " and " + PrintSource(right),
        DamageEndpointKind.Filtered when end.Filter is ObjectFilter.Or(ObjectFilter.HasColor left, ObjectFilter.HasColor right)
            && form == DamageEndWords.SourceAndOr => ColorWord(left) + " and/or " + PrintSource(right),
        DamageEndpointKind.Filtered when end.Filter is ObjectFilter.And(_, ObjectFilter.Or(ObjectFilter.HasColor left, ObjectFilter.HasColor right))
            && form == DamageEndWords.CreatureAnd => ColorWord(left) + " creatures and " + ColorWord(right) + " creatures",
        DamageEndpointKind.Filtered => PrintGroup(end.Filter),
        _ => null,
    };

    private static string? PrintGroup(ObjectFilter? filter)
    {
        if (filter is null) return null;
        if (filter == ObjectFilter.Is(CardType.Artifact)) return "artifacts";
        if (filter == (ObjectFilter.Is(CardType.Creature) & ObjectFilter.Unblocked)) return "unblocked creatures";
        if (filter is ObjectFilter.And(var basis, var quality))
        {
            foreach (var (clause, value) in Qualifiers)
                if (quality == value && PrintGroup(basis) is { } name) return name + clause;
            if (quality is ObjectFilter.PowerCompared power && PrintGroup(basis) is { } creatures)
                return $"{creatures} with power {power.Value} or {(power.AtLeast ? "greater" : "less")}";
        }
        return AffectedGroupFamily.PrintSweepGroup(new Affected.Each(Selector.Permanents(filter), distributive: false))?[4..];
    }

    private static string? PrintSource(ObjectFilter? filter) => filter switch
    {
        ObjectFilter.HasColor color => ColorWord(color) + " sources",
        ObjectFilter.Not { A: ObjectFilter.HasCardSubtype subtype } => "non-" + subtype.Subtype + " sources",
        ObjectFilter.Not { A: ObjectFilter.ControlledByYou } => "sources you don't control",
        _ when filter == TargetPhraseFamily.Colorless => "colorless sources",
        _ => null,
    };

    private static string ColorWord(ObjectFilter.HasColor color) => color.Color.ToString().ToLowerInvariant();
    // Whether an instruction shields "those creatures", which only an earlier instruction's targets can be.
    internal static bool NamesThoseCreatures(string text) => InstructionRows.Starts(text.AsSpan(), Prefix)
        && text.Contains(" " + ThoseCreatures + " ", StringComparison.Ordinal);

    // Whether a paragraph has such an instruction somewhere: its steps then keep the earlier one's targets in view.
    internal static bool ShieldsThoseCreatures(string paragraph) => paragraph.Contains("revent all ", StringComparison.Ordinal)
        && paragraph.Contains(" " + ThoseCreatures + " ", StringComparison.Ordinal);

    internal static EffectDef.StepSubject? SharedReference(string text)
    {
        if (!InstructionRows.Starts(text.AsSpan(), Prefix)) return null;
        if (text.Contains(" to it ", StringComparison.Ordinal) || text.Contains(" by it ", StringComparison.Ordinal))
            return EffectDef.StepSubject.It;
        if (text.Contains(" to that creature ", StringComparison.Ordinal) || text.Contains(" by that creature ", StringComparison.Ordinal))
            return EffectDef.StepSubject.ThatCreature;
        return null;
    }

    private static string DamageWords(DamageKind kind) => kind switch
    {
        DamageKind.Combat => "combat damage",
        DamageKind.Noncombat => "noncombat damage",
        _ => "damage",
    };
}
