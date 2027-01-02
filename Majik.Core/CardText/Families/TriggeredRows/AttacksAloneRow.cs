using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Attacked alone tests the full declaration before qualifying its sole creature (CR 506.5, 508.4).</summary>
internal sealed class AttacksAloneRow : WatchedTriggerEventRow<TriggerDef.AttacksAlone>
{
    internal override string Id => "attacks-alone";

    internal override IEnumerable<TriggerDef> Examples =>
        [new TriggerDef.AttacksAlone(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature)))];

    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.AttacksAlone)trigger).PrintedReference;

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
        | ObjectAttackRow.AttackerOffers;

    protected override string? SourceIn(TriggerDef.AttacksAlone trigger, DefinitionSourceWriter writer) =>
        ObjectAttackRow.Write(trigger.Subject, writer) is { } subject
            ? $"new TriggerDef.AttacksAlone({subject}{(trigger.DirectPlayer ? ", DirectPlayer: true" : "")})"
                + (trigger.PrintedReference is { } reference
                    ? $" {{ PrintedReference = {writer.Self(reference)}{(trigger.OrSubject ? ", OrSubject = true" : "")} }}" : "")
            : null;
}

public sealed class AttacksAloneTriggerFamily : INodeFamily<TriggerDef.AttacksAlone>
{
    private const string Alone = " alone";
    private const string Direct = " a player";
    private const string Attacks = " attacks";

    public string Id => "trigger.attacks-alone";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.AttacksAlone);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 506.5", "CR 508.3a", "CR 508.4");

    public TriggerDef.AttacksAlone? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.EndsWith(Alone, StringComparison.Ordinal)) return null;
        var text = phrase.Text[..^Alone.Length];
        var direct = text.EndsWith(Attacks + Direct, StringComparison.Ordinal);
        if (direct) text = text[..^Direct.Length];
        if (!text.EndsWith(Attacks, StringComparison.Ordinal)) return null;
        if (grammar.Read<TriggerDef.AttacksSelf>(NodeKind.Trigger, phrase with { Text = text })
            is { PrintedReference: { } reference, While: null } self)
            return new(new(ObjectFilter.Is(CardType.Creature)) { SaysWhen = self.SaysWhen }, direct)
                { PrintedReference = reference };

        const string or = " or ";
        var when = text.StartsWith("When ", StringComparison.Ordinal) ? "When " : "Whenever ";
        var join = text.IndexOf(or, StringComparison.Ordinal);
        if (join > when.Length && text.StartsWith(when, StringComparison.Ordinal)
            && SelfReference.IsWholeReference(text[when.Length..join], phrase.Card)
            && grammar.Read<TriggerDef.ObjectAttacks>(NodeKind.Trigger, phrase with { Text = when + text[(join + or.Length)..] })
                is { What: ObjectFilter.IsCommander, Whose: TriggerPlayer.You } commander)
            return new(commander, direct) { PrintedReference = text[when.Length..join], OrSubject = true };

        return grammar.Read<TriggerDef.ObjectAttacks>(NodeKind.Trigger, phrase with { Text = text }) is { } subject
            ? new(subject, direct) : null;
    }

    internal static string Body(TriggerDef.AttacksAlone node) =>
        (node.IsSelf ? node.PrintedReference + Attacks
            : (node.OrSubject ? node.PrintedReference + " or " : "") + ObjectAttacksTriggerFamily.Body(node.Subject))
            + (node.DirectPlayer ? Direct : "") + Alone;

    public string Render(TriggerDef.AttacksAlone node, IRenderer renderer) =>
        (node.Subject.SaysWhen ? "When " : "Whenever ") + Body(node);
}
