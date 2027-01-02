using System.Globalization;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.DamageSubjectKind;

namespace Majik.Core.CardText.Families;

/// <summary>The printed source, recipient, and frequency of an occurrence of damage (CR 120.7, 120.9, 603.2c).</summary>
public sealed class WatchedDamageTriggerFamily : INodeFamily<TriggerDef.WatchedDamage>
{
    private const string DuringTurn = " during your turn";
    private const string SingleSource = " by a single source";
    private const string OneOrMore = "one or more ";
    private const string GroupOpponents = "one or more of your opponents";
    private const string GroupRecipients = "one or more permanents and/or players";
    private const string TapOrDamage = " becomes tapped or is dealt damage";
    private static readonly DamageSubject Unrestricted = new(Any);
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    public string Id => "trigger.watched-damage";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.WatchedDamage);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 120.4b", "CR 120.7", "CR 120.8", "CR 120.9", "CR 603.2c");

    public TriggerDef.WatchedDamage? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var when = text.StartsWith("When ", StringComparison.Ordinal);
        if ((!when && !text.StartsWith("Whenever ", StringComparison.Ordinal))
            || !text.Contains(" damage", StringComparison.Ordinal)) return null;
        var body = text[(when ? 5 : 9)..];
        var during = body.EndsWith(DuringTurn, StringComparison.Ordinal);
        if (during) body = body[..^DuringTurn.Length];
        var result = ReadBody(body, phrase, grammar);
        if (result is null) return null;
        result = result with { SaysWhen = when, DuringYourTurn = during };
        return ((when ? "When " : "Whenever ") + Body(result)) == text ? result : null;
    }

    private static TriggerDef.WatchedDamage? ReadBody(string body, Phrase phrase, IGrammar grammar)
    {
        if (body.EndsWith(TapOrDamage, StringComparison.Ordinal))
            return ReadSubject(body[..^TapOrDamage.Length], phrase, grammar) is { Kind: Permanent, Host: not null } host
                ? new(Unrestricted, host, DamageFrequency.Recipient, Receiving: true, OrTapped: true) : null;
        var groupedDealers = body.StartsWith(OneOrMore, StringComparison.Ordinal);
        var verb = groupedDealers ? " deal " : " deals ";
        var active = body.IndexOf(verb, StringComparison.Ordinal);
        if (active >= 0)
        {
            if (groupedDealers && active <= OneOrMore.Length) return null;
            var by = groupedDealers ? ReadDealerGroup(body[OneOrMore.Length..active], phrase)
                : ReadSubject(body[..active], phrase, grammar);
            var rest = body[(active + verb.Length)..];
            if (by is null || by.Kind == Player || !TriggerDef.WatchedDamage.AnswersForDeparted(by.What)
                || !ReadDamage(ref rest, out var kind, out var minimum)) return null;
            if (rest.Length == 0)
                return minimum == 1 && by.Kind != Self && !groupedDealers
                    ? new(by, Unrestricted, DamageFrequency.Dealer, kind) : null;
            if (!rest.StartsWith(" to ", StringComparison.Ordinal)) return null;
            var words = rest[4..];
            var to = ReadSubject(words, phrase, grammar);
            // CR 120.7, 603.2c: self hits name one player per source and event. A plural
            // dealer names the recipient once, even if more than one dealer hits them.
            if (by.Kind == Self || groupedDealers)
                return kind == DealtDamage.Any && minimum == 1 && words is "a player" or "an opponent"
                    && to is not null ? new(by, to, groupedDealers ? DamageFrequency.Recipient : DamageFrequency.Pair)
                    : null;
            if (to is null || kind == DealtDamage.Combat && to.Kind == Player
                || by.Host is not null && to is { Kind: Player, Whose: not TriggerPlayer.You } && kind == DealtDamage.Any)
                return null;
            return new(by, to, words is GroupOpponents or GroupRecipients ? DamageFrequency.Dealer : DamageFrequency.Pair,
                kind, Minimum: minimum);
        }

        var yourDamage = body.StartsWith("you're dealt ", StringComparison.Ordinal);
        var dealt = body.IndexOf(" is dealt ", StringComparison.Ordinal);
        var group = body.StartsWith("one or more opponents are dealt ", StringComparison.Ordinal);
        if (!yourDamage && dealt < 0 && !group) return null;
        var recipient = group ? new DamageSubject(Player, TriggerPlayer.AnOpponent)
            : yourDamage ? new DamageSubject(Player, TriggerPlayer.You) : ReadSubject(body[..dealt], phrase, grammar);
        if (recipient is null || recipient.Kind is not (Permanent or Player or Self)) return null;
        var damage = body[(group ? "one or more opponents are dealt ".Length : yourDamage ? "you're dealt ".Length : dealt + 10)..];
        if (!ReadDamage(ref damage, out var passiveKind, out var threshold)
            || recipient.Kind == Self && (passiveKind != DealtDamage.Noncombat || threshold != 1)) return null;
        return damage switch
        {
            "" when threshold == 1 => new(Unrestricted, recipient, group ? DamageFrequency.Event : DamageFrequency.Recipient,
                passiveKind, Receiving: true),
            SingleSource when threshold > 1 && !group => new(new(Source), recipient, DamageFrequency.Pair, passiveKind,
                Receiving: true, Minimum: threshold),
            _ => null,
        };
    }

    private static bool ReadDamage(ref string text, out DealtDamage kind, out int minimum)
    {
        kind = text.StartsWith("combat ", StringComparison.Ordinal) ? DealtDamage.Combat
            : text.StartsWith("noncombat ", StringComparison.Ordinal) ? DealtDamage.Noncombat : DealtDamage.Any;
        if (kind != DealtDamage.Any) text = text[(kind == DealtDamage.Combat ? 7 : 10)..];
        minimum = 1;
        var mark = text.IndexOf(" or more damage", StringComparison.Ordinal);
        if (mark > 0)
        {
            if (!int.TryParse(text.AsSpan(0, mark), NumberStyles.None, CultureInfo.InvariantCulture, out minimum)
                || minimum <= 1) return false;
            text = text[(mark + " or more ".Length)..];
        }
        if (!text.StartsWith("damage", StringComparison.Ordinal)) return false;
        text = text[6..];
        return true;
    }

    private static DamageSubject? ReadDealerGroup(string words, Phrase phrase) =>
        PermanentPhrase.Read(words, phrase.Card, plural: true, atAttack: true)
            is { Whose: TriggerPlayer.You, What: var filter, Another: false }
            ? new(Permanent, TriggerPlayer.You, filter) : null;

    private static DamageSubject? ReadSubject(string words, Phrase phrase, IGrammar grammar)
    {
        if (words is "you" or "a player" or "an opponent" or "another player" or GroupOpponents)
            return new(Player, words == "you" ? TriggerPlayer.You : words is "an opponent" or GroupOpponents
                ? TriggerPlayer.AnOpponent : TriggerPlayer.APlayer, Another: words == "another player");
        if (words == GroupRecipients) return new(PermanentsAndPlayers);
        if (SelfReference.IsWholeReference(words, phrase.Card)) return new(Self, Self: words);
        if (words is "enchanted creature" or "equipped creature"
            && grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = words }) is { } host)
            return new(Permanent, What: Creature, Host: host);
        if (words is "a permanent") return new(Permanent);
        if (words is "a source" or "a source you control" or "a source an opponent controls"
            or "a noncreature source you control" or "a red source you control" or "a source you control other than this artifact"
            or "a spell" or "an instant or sorcery spell you control")
            return new(words switch
            {
                "a noncreature source you control" => NoncreatureSource,
                "a spell" => Spell,
                "an instant or sorcery spell you control" => InstantOrSorcery,
                _ => Source,
            }, words.EndsWith("an opponent controls", StringComparison.Ordinal) ? TriggerPlayer.AnOpponent
                : words.Contains("you control", StringComparison.Ordinal) ? TriggerPlayer.You : TriggerPlayer.APlayer,
                words == "a red source you control" ? ObjectFilter.Is(ManaColor.Red) : null,
                Another: words.EndsWith("other than this artifact", StringComparison.Ordinal));
        return PermanentPhrase.Read(words, phrase.Card, either: true, atAttack: true) is { } permanent
            ? new(Permanent, permanent.Whose, permanent.What, Another: permanent.Another) : null;
    }

    public string Render(TriggerDef.WatchedDamage node, IRenderer renderer) =>
        (node.SaysWhen ? "When " : "Whenever ") + Body(node);

    internal static string Body(TriggerDef.WatchedDamage node)
    {
        var damage = (node.Kind == DealtDamage.Combat ? "combat " : node.Kind == DealtDamage.Noncombat ? "noncombat " : "")
            + (node.Minimum > 1 ? FormattableString.Invariant($"{node.Minimum} or more ") : "") + "damage";
        if (node.OrTapped) return Subject(node.To) + TapOrDamage;
        if (node.Receiving)
            return (node.Frequency == DamageFrequency.Event ? "one or more opponents are dealt "
                    : node.To is { Kind: Player, Whose: TriggerPlayer.You } ? "you're dealt " : Subject(node.To) + " is dealt ")
                + damage + (node.Minimum > 1 ? SingleSource : "") + (node.DuringYourTurn ? DuringTurn : "");
        var to = node.Frequency == DamageFrequency.Dealer ? node.To.Kind switch
        {
            Player => GroupOpponents,
            PermanentsAndPlayers => GroupRecipients,
            _ => null,
        } : Subject(node.To);
        var dealer = node is { Frequency: DamageFrequency.Recipient, By: { Kind: Permanent, What: { } filter } }
            ? OneOrMore + PermanentPhrase.Print(new(filter, node.By.Whose, node.By.Another), plural: true, atAttack: true) + " deal "
            : Subject(node.By) + " deals ";
        return dealer + damage + (to is null ? "" : " to " + to)
            + (node.DuringYourTurn ? DuringTurn : "");
    }

    private static string? Subject(DamageSubject subject) => subject.Kind switch
    {
        Self => subject.Self,
        Player => subject.Whose switch
        {
            TriggerPlayer.You => "you",
            TriggerPlayer.AnOpponent => "an opponent",
            _ => subject.Another ? "another player" : "a player",
        },
        Permanent when subject.Host is { Attachment: Attachment.Equipped } => "equipped creature",
        Permanent when subject.Host is { Attachment: Attachment.Enchanted } => "enchanted creature",
        Permanent when subject.What is null => "a permanent",
        Permanent => PermanentPhrase.Print(new(subject.What, subject.Whose, subject.Another), either: true, atAttack: true),
        Source when subject.Whose == TriggerPlayer.AnOpponent => "a source an opponent controls",
        Source when subject.Whose == TriggerPlayer.You => subject.What is ObjectFilter.HasColor { Color: ManaColor.Red } ? "a red source you control"
            : subject.Another ? "a source you control other than this artifact" : "a source you control",
        Source => "a source",
        NoncreatureSource => "a noncreature source you control",
        InstantOrSorcery => "an instant or sorcery spell you control",
        Spell => "a spell",
        _ => null,
    };
}
