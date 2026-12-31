using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [this creature or] [a|an|another] [permanent] [you control] [dies | is put into a graveyard from the battlefield |
/// leaves the battlefield]", "Whenever one or more [other] [permanents] [you control] [die | ...]" and "When[ever]
/// [enchanted|equipped] creature [dies | leaves the battlefield]" (CR 700.4, 603.6c, 603.10a, 603.2c). The permanent is read by
/// <see cref="PermanentPhrase"/>, with the words a departing permanent is asked (its counters and toughness), and the host by
/// the family of <see cref="Affected.AttachedHost"/>; this family reads only what is around them. "Your graveyard" and
/// "an opponent's graveyard" ask the departing card's owner (CR 400.3).
/// </summary>
public sealed class ObjectLeavesTriggerFamily : INodeFamily<TriggerDef.ObjectLeaves>
{
    private const string Whenever = "Whenever ";
    private const string When = "When ";
    private const string OrAnother = " or another ";

    public string Id => "trigger.object-leaves";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.ObjectLeaves);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 603.2c", "CR 603.6c", "CR 603.10a",
        "CR 700.4", "CR 109.5", "CR 102.3", "CR 201.5", "CR 303.4", "CR 301.5");

    public TriggerDef.ObjectLeaves? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var saysWhen = text.StartsWith(When, StringComparison.Ordinal);
        if (!saysWhen && !text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        var rest = text[(saysWhen ? When.Length : Whenever.Length)..];

        var plural = rest.StartsWith(ObjectLeavesWords.OneOrMore, StringComparison.Ordinal);
        if (plural) rest = rest[ObjectLeavesWords.OneOrMore.Length..];
        if (!plural && rest.EndsWith(" graveyard from the battlefield", StringComparison.Ordinal)
            && ReadGraveyardDestination(rest, phrase, saysWhen) is { } destination) return destination;

        if (!plural && saysWhen && rest == "enchanted artifact is put into a graveyard")
            return Host(CardType.Artifact, Attachment.Enchanted, DepartureEvent.PutIntoGraveyard, saysWhen);

        foreach (var to in Enum.GetValues<DepartureEvent>())
        {
            var verb = ObjectLeavesWords.Verb(to, plural);
            if (!rest.EndsWith(verb, StringComparison.Ordinal) || rest.Length <= verb.Length) continue;
            var subject = rest[..^verb.Length];
            if (!plural && subject == "enchanted permanent" && to == DepartureEvent.GraveyardOrExile)
                return Host(null, Attachment.Enchanted, to, saysWhen);
            if (ObjectLeavesWords.AttachmentOf(subject) is { } attachment)
                return !plural ? Host(CardType.Creature, attachment, to, saysWhen) : null;
            if (saysWhen) return null;
            return plural ? ReadGroup(subject, to, phrase) : ReadOne(subject, to, phrase);
        }

        return null;
    }

    private static TriggerDef.ObjectLeaves Host(CardType? type, Attachment attachment, DepartureEvent to, bool saysWhen) =>
        new(TriggerPlayer.APlayer, type is { } named ? ObjectFilter.Is(named) : ObjectFilter.Any, to)
        {
            Host = new Affected.AttachedHost(attachment),
            SaysWhen = saysWhen,
        };

    private static TriggerDef.ObjectLeaves? ReadGraveyardDestination(string rest, Phrase phrase, bool saysWhen)
    {
        const DepartureEvent to = DepartureEvent.PutIntoGraveyard;
        foreach (var whose in new[] { TriggerPlayer.You, TriggerPlayer.AnOpponent, TriggerPlayer.APlayer })
        {
            var verb = ObjectLeavesWords.Verb(to, plural: false, whose);
            if (!rest.EndsWith(verb, StringComparison.Ordinal)) continue;
            return ReadOne(rest[..^verb.Length], to, phrase) is { } read
                ? read with { GraveyardOf = whose, SaysWhen = saysWhen } : null;
        }

        return null;
    }

    private static TriggerDef.ObjectLeaves? ReadGroup(string subject, DepartureEvent to, Phrase phrase)
    {
        var another = subject.StartsWith(ObjectLeavesWords.Other, StringComparison.Ordinal);
        if (another) subject = subject[ObjectLeavesWords.Other.Length..];
        // The return-to-hand form uses the same noun grammar. Its games cover type exclusion at departure.
        return PermanentPhrase.Read(subject, phrase.Card, plural: true, departure: to != DepartureEvent.ReturnsToHand) is { } read
            && (to != DepartureEvent.ReturnsToHand || ObjectLeavesWords.IsReturnNoun(read.What))
            ? new TriggerDef.ObjectLeaves(read.Whose, read.What, to, another, OneOrMore: true)
            : null;
    }

    private static TriggerDef.ObjectLeaves? ReadOne(string subject, DepartureEvent to, Phrase phrase)
    {
        if (to == DepartureEvent.ReturnsToHand) return null;
        string? self = null;
        if (subject.IndexOf(OrAnother, StringComparison.Ordinal) is var join and > 0)
        {
            self = subject[..join];
            if (self == WholeLineFamily.OwnName || !SelfReference.IsWholeReference(self, phrase.Card)) return null;
            subject = subject[(join + " or ".Length)..];
        }

        if (PermanentPhrase.Read(subject, phrase.Card, departure: true, either: true) is not { } read) return null;
        if (self is not null && !read.Another) return null;
        return new TriggerDef.ObjectLeaves(read.Whose, read.What, to, read.Another, OrSelf: self is not null,
            PrintedReference: self);
    }

    public string Render(TriggerDef.ObjectLeaves node, IRenderer renderer) =>
        (node.SaysWhen ? When : Whenever)
        + (ObjectLeavesWords.Of(node) ?? throw new InvalidOperationException($"{Id} does not write {node}."));
}

/// <summary>The words of an <see cref="TriggerDef.ObjectLeaves"/> after "When" or "Whenever".</summary>
internal static class ObjectLeavesWords
{
    internal const string OneOrMore = "one or more ";
    internal const string Other = "other ";
    private const string EnchantedCreature = "enchanted creature";
    private const string EquippedCreature = "equipped creature";

    internal static bool IsReturnNoun(ObjectFilter what) =>
        what is ObjectFilter.And(ObjectFilter.AnyObject, ObjectFilter.Not(ObjectFilter.HasCardType));

    internal static string Verb(DepartureEvent to, bool plural, TriggerPlayer? graveyardOf = null) => to switch
    {
        DepartureEvent.Dies => plural ? " die" : " dies",
        DepartureEvent.PutIntoGraveyard => (plural ? " are" : " is") + " put into " + (graveyardOf switch
        {
            TriggerPlayer.You => "your",
            TriggerPlayer.AnOpponent => "an opponent's",
            TriggerPlayer.APlayer => "a player's",
            _ => "a",
        }) + " graveyard from the battlefield",
        DepartureEvent.ReturnsToHand => plural ? " are returned to hand" : " is returned to hand",
        DepartureEvent.Exiled => plural ? " are exiled from the battlefield" : " is exiled from the battlefield",
        DepartureEvent.GraveyardOrExile => plural ? " die or are put into exile" : " dies or is put into exile",
        DepartureEvent.LeavesWithoutDying => plural ? " leave the battlefield without dying" : " leaves the battlefield without dying",
        _ => plural ? " leave the battlefield" : " leaves the battlefield",
    };

    internal static Attachment? AttachmentOf(string subject) => subject switch
    {
        EnchantedCreature => Attachment.Enchanted,
        EquippedCreature => Attachment.Equipped,
        _ => null,
    };

    /// <summary>"a creature you control dies", "one or more other creatures die", "enchanted creature leaves the battlefield";
    /// null when the record is not words a line can say.</summary>
    internal static string? Of(TriggerDef.ObjectLeaves trigger)
    {
        if (trigger.To == DepartureEvent.ReturnsToHand
            && (trigger is not { OneOrMore: true, Host: null, GraveyardOf: null } || !IsReturnNoun(trigger.What)))
            return null;
        var verb = Verb(trigger.To, trigger.OneOrMore, trigger.GraveyardOf);
        // An Aura on a land or an artifact (AttachedDepartureReturnFamily). This family reads a creature's host only.
        if (trigger is { Host.Attachment: Attachment.Enchanted, What: ObjectFilter.HasCardType { Type: CardType.Artifact or CardType.Land } other })
            return "enchanted " + SliceInfo.Lower(other.Type.ToString())
                + (trigger.To == DepartureEvent.PutIntoGraveyard ? " is put into a graveyard" : verb);
        if (trigger is { Host.Attachment: Attachment.Enchanted, What: ObjectFilter.AnyObject, To: DepartureEvent.GraveyardOrExile })
            return "enchanted permanent" + verb;
        if (trigger.Host is { } host)
            return trigger is { Whose: TriggerPlayer.APlayer, Another: false, OrSelf: false, OneOrMore: false,
                    PrintedReference: null, What: ObjectFilter.HasCardType { Type: CardType.Creature } }
                ? (host.Attachment == Attachment.Enchanted ? EnchantedCreature : EquippedCreature) + verb
                : null;
        if (trigger.SaysWhen && trigger.GraveyardOf is null) return null;
        var noun = PermanentPhrase.Print(
            new PermanentPhrase(trigger.What, trigger.Whose, trigger.Another && !trigger.OneOrMore), trigger.OneOrMore,
            departure: trigger.To != DepartureEvent.ReturnsToHand, either: true);
        if (noun is null) return null;
        if (trigger.OneOrMore)
            return trigger.OrSelf || trigger.PrintedReference is not null ? null
                : OneOrMore + (trigger.Another ? Other : "") + noun + verb;
        if (trigger.OrSelf)
        {
            if (!trigger.Another || trigger.PrintedReference is null) return null;
            noun = $"{trigger.PrintedReference} or {noun}";
        }
        else if (trigger.PrintedReference is not null) return null;

        return noun + verb;
    }
}
