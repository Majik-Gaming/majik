using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A sacrifice event (CR 701.21a, 603.10a). It offers the source and its controller to the instruction.</summary>
internal sealed class SacrificeRow : WatchedTriggerEventRow<TriggerDef.Sacrifices>
{
    internal override string Id => "sacrifice";
    internal override bool LooksBack => true;

    internal override IEnumerable<TriggerDef> Examples =>
    [
        new TriggerDef.Sacrifices(ObjectFilter.Is(CardSubtype.Clue)),
        new TriggerDef.Sacrifices(ObjectFilter.Is(CardType.Creature), Another: true, OneOrMore: true),
        new TriggerDef.Sacrifices(null, PrintedReference: "this creature"),
        new TriggerDef.Sacrifices(ObjectFilter.Is(CardType.Creature), Another: true, PrintedReference: "this creature"),
    ];

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.Once | TriggerOffer.NewToken
        | (trigger is TriggerDef.Sacrifices { What: not null } ? TriggerOffer.SourcePermanent : TriggerOffer.None);

    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.Sacrifices)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.Sacrifices.PrintedReference);

    protected override string? SourceIn(TriggerDef.Sacrifices trigger, DefinitionSourceWriter writer)
    {
        var filter = trigger.What is not { } what ? "null" : writer.Filter(what);
        if (filter is null) return null;
        var another = trigger.Another ? ", Another: true" : "";
        var grouped = trigger.OneOrMore ? ", OneOrMore: true" : "";
        var self = trigger.PrintedReference is { } reference ? $", PrintedReference: {writer.Self(reference)}" : "";
        return $"new TriggerDef.Sacrifices({filter}{another}{grouped}{self})";
    }
}

/// <summary>"Whenever you sacrifice" followed by a permanent phrase (CR 701.21a, 603.2c, 603.10a).</summary>
public sealed class SacrificeTriggerFamily : INodeFamily<TriggerDef.Sacrifices>
{
    internal const string Head = "Whenever you sacrifice ";
    private const string Group = "one or more ";
    private const string Other = "other ";
    private const string OrAnother = " or another ";

    public string Id => "trigger.sacrifice";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.Sacrifices);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2c", "CR 603.10a", "CR 701.21a");

    public TriggerDef.Sacrifices? Read(Phrase phrase, IGrammar grammar) =>
        ReadHead(phrase.Text, phrase.Card);

    internal static TriggerDef.Sacrifices? ReadHead(string text, CardEntity? card)
    {
        if (!text.StartsWith(Head, StringComparison.Ordinal)) return null;
        var noun = text[Head.Length..];
        string? self = null;
        var either = noun.IndexOf(OrAnother, StringComparison.Ordinal);
        if (either > 0 && IsSelf(noun[..either], card))
        {
            self = noun[..either];
            noun = noun[(either + " or ".Length)..];
        }
        else if (IsSelf(noun, card))
        {
            return new(null, PrintedReference: noun);
        }

        var grouped = noun.StartsWith(Group, StringComparison.Ordinal);
        if (grouped) noun = noun[Group.Length..];
        var other = grouped && noun.StartsWith(Other, StringComparison.Ordinal);
        if (other) noun = noun[Other.Length..];
        return PermanentPhrase.Read(noun, card, plural: grouped, departure: true, either: true)
                is { Whose: TriggerPlayer.APlayer } permanent
            ? new(permanent.What, permanent.Another || other, grouped, self) : null;
    }

    private static bool IsSelf(string noun, CardEntity? card) =>
        noun != WholeLineFamily.OwnName && SelfReference.IsWholeReference(noun, card);

    public string Render(TriggerDef.Sacrifices node, IRenderer renderer) => Head + Noun(node);

    internal static string Words(TriggerDef.Sacrifices node) => "you sacrifice " + Noun(node);

    private static string? Noun(TriggerDef.Sacrifices node)
    {
        if (node.What is not { } filter) return node.PrintedReference;
        var noun = PermanentPhrase.Print(new(filter, TriggerPlayer.APlayer, node.Another && !node.OneOrMore),
            plural: node.OneOrMore, departure: true, either: true);
        if (noun is null) return null;
        if (node.OneOrMore) return Group + (node.Another ? Other : "") + noun;
        return node.PrintedReference is { } self ? $"{self} or {noun}" : noun;
    }
}
