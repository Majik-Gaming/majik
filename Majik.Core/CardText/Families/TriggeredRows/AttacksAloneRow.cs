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

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
        | ObjectAttackRow.AttackerOffers;

    protected override string? SourceIn(TriggerDef.AttacksAlone trigger, DefinitionSourceWriter writer) =>
        ObjectAttackRow.Write(trigger.Subject, writer) is { } subject
            ? $"new TriggerDef.AttacksAlone({subject}{(trigger.DirectPlayer ? ", DirectPlayer: true" : "")})" : null;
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
        return text.EndsWith(Attacks, StringComparison.Ordinal)
            && grammar.Read<TriggerDef.ObjectAttacks>(NodeKind.Trigger, phrase with { Text = text }) is { } subject
            ? new(subject, direct) : null;
    }

    internal static string Body(TriggerDef.AttacksAlone node) =>
        ObjectAttacksTriggerFamily.Body(node.Subject) + (node.DirectPlayer ? Direct : "") + Alone;

    public string Render(TriggerDef.AttacksAlone node, IRenderer renderer) =>
        renderer.Render(NodeKind.Trigger, node.Subject) + (node.DirectPlayer ? Direct : "") + Alone;
}
