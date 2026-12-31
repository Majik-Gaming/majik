using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 614.9. Read the new recipient and reuse the shared match for the damage being moved.</summary>
internal static class DamageRedirectWords
{
    internal const string All = "all ";
    internal const string Next = "the next time ";
    internal const string Choose = "choose a creature or planeswalker you control. ";
    internal const string Untapped = "as long as this creature is untapped, ";
    private const string Instead = " instead";
    private const string Passive = " is dealt to ";
    private const string Active = " deals that damage to ";

    internal static bool IsCandidate(string text) =>
        text.AsSpan().TrimEnd().TrimEnd('.').TrimEnd().EndsWith(Instead, StringComparison.Ordinal)
        && (InstructionRows.Starts(text.AsSpan(), Choose) || InstructionRows.Starts(text.AsSpan(), Next)
            || InstructionRows.Starts(text.AsSpan(), All) && text.Contains("damage that ", StringComparison.Ordinal));

    internal static (DamageMatch Match, DamageDestination Destination, bool NextEvent, DamageWording Wording, bool ActiveOutcome, bool Equipped)? Read(
        Phrase phrase, IGrammar grammar, bool standing = false)
    {
        var normalized = phrase.Card is { } card ? SelfReference.Normalise(phrase.Text, card) : phrase.Text;
        var text = normalized.TrimEnd().TrimEnd('.').TrimEnd().Replace("~", "this creature", StringComparison.Ordinal);
        if (!text.EndsWith(Instead, StringComparison.Ordinal)) return null;
        text = text[..^Instead.Length];
        var chosen = !standing && InstructionRows.Starts(text.AsSpan(), Choose);
        if (chosen) text = text[Choose.Length..];
        var next = !standing && InstructionRows.Starts(text.AsSpan(), Next);
        if (!next && !InstructionRows.Starts(text.AsSpan(), All)) return null;
        text = text[(next ? Next.Length : All.Length)..];

        string subject;
        string output;
        string? actor = null;
        var comma = text.IndexOf(", ", StringComparison.Ordinal);
        var passive = text.IndexOf(Passive, StringComparison.Ordinal);
        if (next)
        {
            if (comma < 0 || !NextSubject(text[..comma], out subject)) return null;
            var clause = text[(comma + 2)..];
            if (clause.StartsWith("that damage" + Passive, StringComparison.Ordinal))
                output = clause[("that damage" + Passive).Length..];
            else if (clause.IndexOf(Active, StringComparison.Ordinal) is > 0 and var action
                && clause[..action] is "that source" or "that spell" or "that creature" or "it")
            {
                actor = clause[..action];
                output = clause[(action + Active.Length)..];
            }
            else return null;
        }
        else
        {
            if (passive < 0) return null;
            subject = text[..passive];
            output = text[(passive + Passive.Length)..];
        }

        if (standing == subject.Contains(" this turn", StringComparison.Ordinal)) return null;
        var input = DamageMatchPhrase.Prefix + subject + (standing ? " this turn" : "");
        if (DamageMatchPhrase.Read(phrase with { Text = input }, grammar, redirect: true) is not { } read) return null;
        var (match, wording) = read;
        // NextSubject introduces ''that'' for the shared reader. The printed next-event sentence has no such prefix.
        if (next && wording.Order == DamageWordOrder.ActiveThat) wording = wording with { Order = DamageWordOrder.Active };
        if (actor is not null && actor != ActingSource(match.From.Kind)) return null;
        var destination = ReadDestination(output, phrase, grammar, match, chosen, standing);
        return destination is null ? null : (match, destination, next, wording, actor is not null, output == "equipped creature");
    }

    internal static string? Print(DamageMatch match, DamageDestination destination, bool nextEvent, DamageWording wording,
        IRenderer renderer, bool standing = false, bool activeOutcome = false, bool equipped = false, string? self = null)
    {
        var subject = DamageMatchPhrase.PrintSubject(match, wording, renderer, !standing, nextEvent, self);
        var recipient = destination.Kind switch
        {
            DamageDestinationKind.Self => self ?? "this creature",
            DamageDestinationKind.Attached => equipped ? "equipped creature" : "enchanted creature",
            DamageDestinationKind.You => "you",
            DamageDestinationKind.Source => "itself",
            DamageDestinationKind.SourceController when match.From.Kind == DamageEndpointKind.ChosenSource => "that source's controller",
            DamageDestinationKind.SourceController when match.From.Kind == DamageEndpointKind.Target
                && renderer.Target(match.From.Slot).Description.EndsWith(" spell", StringComparison.Ordinal) => "that spell's controller",
            DamageDestinationKind.SourceController or DamageDestinationKind.RecipientController => "its controller",
            DamageDestinationKind.Target => renderer.Target(destination.Slot).Description,
            DamageDestinationKind.ChosenPermanent => "the chosen permanent",
            _ => null,
        };
        if (subject is null || recipient is null) return null;
        var ending = recipient + Instead;
        if (nextEvent)
        {
            var actor = ActingSource(match.From.Kind);
            if (activeOutcome && actor is null) return null;
            return Next + subject + ", " + (activeOutcome ? actor + Active : "that damage" + Passive) + ending;
        }
        return (destination.Kind == DamageDestinationKind.ChosenPermanent ? "choose a creature or planeswalker you control. All " : All)
            + subject + Passive + ending;
    }

    private static string? ActingSource(DamageEndpointKind kind) => kind switch
    {
        DamageEndpointKind.ChosenSource => "that source",
        DamageEndpointKind.Spell => "that spell",
        DamageEndpointKind.Target => "that creature",
        DamageEndpointKind.Self => "it",
        _ => null,
    };

    private static bool NextSubject(string text, out string subject)
    {
        const string Damage = "damage ";
        const string Combat = "combat damage ";
        const string Verb = " would deal ";
        subject = text;
        var damage = text.StartsWith(Combat, StringComparison.Ordinal) ? Combat : Damage;
        if (text.StartsWith(damage + "would be dealt", StringComparison.Ordinal))
        {
            subject = damage + "that " + text[damage.Length..];
            return true;
        }
        if (text.IndexOf(Verb, StringComparison.Ordinal) is not (> 0 and var verb)) return false;
        var rest = text[(verb + Verb.Length)..];
        var kind = rest.StartsWith("combat damage", StringComparison.Ordinal) ? "combat damage" : "damage";
        if (!rest.StartsWith(kind + " ", StringComparison.Ordinal)) return false;
        subject = $"{kind} that {text[..verb]} would deal{rest[kind.Length..]}";
        return true;
    }

    private static DamageDestination? ReadDestination(string words, Phrase phrase, IGrammar grammar, DamageMatch match,
        bool chosen, bool standing)
    {
        var kind = words switch
        {
            "the chosen permanent" when chosen => DamageDestinationKind.ChosenPermanent,
            "this creature" when !chosen => DamageDestinationKind.Self,
            "enchanted creature" or "equipped creature" when standing => DamageDestinationKind.Attached,
            "you" when !chosen => DamageDestinationKind.You,
            "itself" when match.From.Kind is DamageEndpointKind.Self or DamageEndpointKind.Target => DamageDestinationKind.Source,
            "that source's controller" when match.From.Kind == DamageEndpointKind.ChosenSource => DamageDestinationKind.SourceController,
            "that spell's controller" when match.From is { Kind: DamageEndpointKind.Spell or DamageEndpointKind.Target } =>
                DamageDestinationKind.SourceController,
            "its controller" when standing && match.To.Kind == DamageEndpointKind.Attached => DamageDestinationKind.RecipientController,
            "its controller" when match.From.Kind is DamageEndpointKind.Target or DamageEndpointKind.Spell => DamageDestinationKind.SourceController,
            _ => (DamageDestinationKind?)null,
        };
        if (kind is { } named) return new(named);
        if (standing || chosen) return null;
        var another = words.StartsWith("another target ", StringComparison.Ordinal);
        var target = words == "any target" ? TargetSpec.AnyTarget()
            : grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = another ? words["another ".Length..] : words });
        if (target is null || !SourceDamagePhrase.IsDamageable(target, upToOne: false)) return null;
        if (another)
        {
            if (match.To.Kind != DamageEndpointKind.Target) return null;
            target = target with { Rules = target.Rules with { DistinctFromRequest = match.To.Slot }, Description = words };
        }
        return new(DamageDestinationKind.Target, grammar.DeclareTarget(target));
    }
}
