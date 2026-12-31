using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A single ability watches the bearer's attack and block declarations (CR 508.3a, 509.3a).</summary>
public sealed class AttacksOrBlocksSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.AttacksOrBlocksSelf>(
    "trigger.attacks-or-blocks-self", "Whenever ", "attacks or blocks", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 508.3a", "CR 509.3a")
{
    public override TriggerDef.AttacksOrBlocksSelf? Read(Phrase phrase, IGrammar grammar)
    {
        var whileAt = phrase.Text.IndexOf(ConditionPhrases.While, StringComparison.Ordinal);
        if (whileAt >= 0)
            return ConditionPhrases.AtDeclaration(phrase, whileAt) is { } qualification
                && base.Read(phrase with { Text = phrase.Text[..whileAt] }, grammar) is { } self
                    ? self with { While = qualification } : null;

        const string when = "When ";
        const string eitherEvent = " attacks or blocks";
        if (phrase.Text.StartsWith(when, StringComparison.Ordinal)
            && phrase.Text.EndsWith(eitherEvent, StringComparison.Ordinal)
            && AffectedAttachedFamily.ReadForSource(grammar, phrase, phrase.Text[when.Length..^eitherEvent.Length])
                is { Attachment: Attachment.Enchanted, AnyPermanent: false } host)
            return new() { SaysWhen = true, Host = host };

        if (ReadSelf(phrase, "When ", " attacks or blocks") is { } either) return new(either) { SaysWhen = true };
        return ReadSelf(phrase, "When ", " blocks") is { } blocker
            ? new(blocker) { SaysWhen = true, OnlyBlocks = true } : base.Read(phrase, grammar);
    }

    public override string Render(TriggerDef.AttacksOrBlocksSelf node, IRenderer renderer) =>
        (node.Host is { } host ? $"When {renderer.Render(NodeKind.Filter, host)} {node.Words}"
            : node.SaysWhen ? $"When {node.PrintedReference} {node.Words}" : base.Render(node, renderer))
        + ConditionPhrases.PrintWhile(node.While, renderer);
}
