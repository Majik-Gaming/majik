using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class BecomesTappedRow : WatchedTriggerEventRow<TriggerDef.BecomesTapped>
{
    internal override string Id => "becomes-tapped";

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
        // No line of the pool says "that creature" of another permanent's untap, so none is proved; its controller is
        // ("that permanent's controller").
        | (trigger is TriggerDef.BecomesTapped { PrintedReference: null, Untapped: false } ? TriggerOffer.Object : TriggerOffer.None)
        | (trigger is TriggerDef.BecomesTapped { Attached: not null } or TriggerDef.BecomesTapped { Untapped: true, PrintedReference: null }
            ? TriggerOffer.ObjectController : TriggerOffer.None)
        | (trigger is TriggerDef.BecomesTapped { PrintedReference: null, Untapped: false, What: ObjectFilter.HasCardType { Type: CardType.Creature } }
            ? TriggerOffer.BattlefieldCreature : TriggerOffer.None)
        | (trigger is TriggerDef.BecomesTapped { Attached: "equipped creature" } ? TriggerOffer.DamageDealer : TriggerOffer.None);

    // Re-tapping a permanent in response to its tap is not a second event (CR 603.2e).
    internal override IEnumerable<TriggerDef> Examples =>
    [
        new TriggerDef.BecomesTapped("this creature"),
        new TriggerDef.BecomesTapped(What: ObjectFilter.Is(CardType.Creature), Whose: TriggerPlayer.You),
        new TriggerDef.BecomesTapped(What: ObjectFilter.Is(CardType.Land), Attached: "enchanted land", SaysWhen: true),
        new TriggerDef.BecomesTapped(What: ObjectFilter.Is(CardType.Creature), Attached: "equipped creature"),
        new TriggerDef.BecomesTapped("this creature", Untapped: true),
        new TriggerDef.BecomesTapped(What: ObjectFilter.Any, Untapped: true),
        new TriggerDef.BecomesTapped(What: ObjectFilter.Any, Whose: TriggerPlayer.You, Untapped: true),
    ];

    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.BecomesTapped)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.BecomesTapped.PrintedReference);
    internal override string HostReferenceParameter => nameof(TriggerDef.BecomesTapped.Attached);

    protected override string? SourceIn(TriggerDef.BecomesTapped trigger, DefinitionSourceWriter writer)
    {
        if (trigger.PrintedReference is { } self)
            return $"new TriggerDef.BecomesTapped({writer.Self(self)}{When()}{Direction()})" + (trigger.PaidPrice is { } price
                ? $" {{ PaidPrice = OptionalPriceKind.{price} }}" : "");
        if (trigger.What is not { } what || writer.Filter(what) is not { } filter) return null;
        var attached = trigger.Attached is { } host ? $", Attached: {DefinitionLiterals.Literal(host)}" : "";
        var whose = trigger.Whose == TriggerPlayer.APlayer ? "" : $", Whose: TriggerPlayer.{trigger.Whose}";
        return $"new TriggerDef.BecomesTapped(What: {filter}{whose}{(trigger.Another ? ", Another: true" : "")}{attached}{When()}{Direction()})";

        string When() => trigger.SaysWhen ? ", SaysWhen: true" : "";
        string Direction() => trigger.Untapped ? ", Untapped: true" : "";
    }
}

/// <summary>One tap or untap event (CR 603.2e). Its subject does not identify who tapped it or whether it produced
/// mana.</summary>
public sealed class BecomesTappedTriggerFamily : INodeFamily<TriggerDef.BecomesTapped>
{
    private const string When = "When ";
    private const string Whenever = "Whenever ";
    private const string TappedVerb = " becomes tapped";
    private const string TeamworkVerb = TappedVerb + " to pay a teamwork cost";
    private const string UntappedVerb = " becomes untapped";

    public string Id => "trigger.becomes-tapped";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.BecomesTapped);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2e", "CR 701.26a", "CR 701.26b", "CR 106.12a");

    public TriggerDef.BecomesTapped? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var teamwork = text.EndsWith(TeamworkVerb, StringComparison.Ordinal);
        var untapped = text.EndsWith(UntappedVerb, StringComparison.Ordinal);
        if (!teamwork && !untapped && !text.EndsWith(TappedVerb, StringComparison.Ordinal)) return null;
        var verb = teamwork ? TeamworkVerb : untapped ? UntappedVerb : TappedVerb;
        var saysWhen = text.StartsWith(When, StringComparison.Ordinal);
        if (!saysWhen && !text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        var start = saysWhen ? When.Length : Whenever.Length;
        if (text.Length <= start + verb.Length) return null;
        var subject = text[start..^verb.Length];

        if (subject != WholeLineFamily.OwnName && SelfReference.IsWholeReference(subject, phrase.Card))
            return new(subject, SaysWhen: saysWhen, Untapped: untapped)
                { PaidPrice = teamwork ? OptionalPriceKind.Teamwork : null };
        if (teamwork) return null;
        var host = subject switch
        {
            "enchanted creature" or "equipped creature" => CardType.Creature,
            "enchanted land" => CardType.Land,
            "enchanted artifact" => CardType.Artifact,
            "enchanted permanent" => (CardType?)null,
            _ => null,
        };
        // A host that becomes untapped has no game yet: Fishing Pole, the only such line, also needs its bait counters.
        if (host is not null || subject == "enchanted permanent")
            return untapped ? null : new(What: host is { } type ? ObjectFilter.Is(type) : ObjectFilter.Any,
                Attached: subject, SaysWhen: saysWhen);
        // "A permanent" with no type is said of an untap only: no line of the pool says it of a tap.
        return PermanentPhrase.Read(subject, phrase.Card) is { What: ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype } named
            ? new(What: named.What, Whose: named.Whose, Another: named.Another, SaysWhen: saysWhen, Untapped: untapped)
            : untapped && PermanentPhrase.Read(subject, phrase.Card) is { What: ObjectFilter.AnyObject, Another: false } any
                ? new(What: any.What, Whose: any.Whose, SaysWhen: saysWhen, Untapped: true) : null;
    }

    public string Render(TriggerDef.BecomesTapped node, IRenderer renderer) => (node.SaysWhen ? When : Whenever) + node.Words;

    internal static string VerbOf(TriggerDef.BecomesTapped node) => node.PaidPrice == OptionalPriceKind.Teamwork
        ? TeamworkVerb : node.Untapped ? UntappedVerb : TappedVerb;

    internal static string? Subject(TriggerDef.BecomesTapped node) => node.PrintedReference ?? node.Attached
        ?? (node.What is { } what ? PermanentPhrase.Print(new(what, node.Whose, node.Another)) : null);
}
