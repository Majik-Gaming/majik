using Majik.Core.Definitions;
using Majik.Core.CardData;

namespace Majik.Core.CardText.Families;

/// <summary>The permanent the card is attached to: "enchanted creature" on an Aura (CR 303.4), "equipped creature" on an
/// Equipment (CR 301.5). The printed word identifies its host, including after a change of source subtype (CR 301.5f, 303.4m). The host is the one
/// it is attached to as the effect resolves, and what the source was attached to when it has left (CR 608.2h).</summary>
public sealed class AffectedAttachedFamily : INodeFamily<Affected.AttachedHost>
{
    public string Id => "affected.attached";

    public NodeKind Kind => NodeKind.Filter;

    public Type NodeType => typeof(Affected.AttachedHost);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 303.4", "CR 301.5", "CR 608.2h", "CR 611.2c"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
        DependsOn = ["Majik-Gaming/majik#5459"],
        Exclusions =
        [
            new ScenarioExclusion(Scenario.Replacement, "CR 611.1, 614.1: what an effect affects is a description of objects, not an event; no replacement effect applies to it"),
        ],
    };

    public Affected.AttachedHost? Read(Phrase phrase, IGrammar grammar)
    {
        return SliceInfo.Lower(phrase.Text) switch
        {
            "enchanted creature" => new(Attachment.Enchanted),
            "enchanted permanent" => new(Attachment.Enchanted) { AnyPermanent = true },
            "equipped creature" => new(Attachment.Equipped),
            _ => null,
        };
    }

    internal static Affected.AttachedHost? ReadForSource(IGrammar grammar, Phrase phrase, string subject) =>
        grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = subject }) is { } host
            && Offers(phrase.Card, host.Attachment) ? host : null;

    internal static bool Offers(CardEntity? card, Attachment attachment)
    {
        if (card is null) return false;
        var name = attachment == Attachment.Enchanted ? "Aura" : "Equipment";
        var dash = card.TypeLine.IndexOf('—');
        if (dash < 0) dash = card.TypeLine.IndexOf(" - ", StringComparison.Ordinal) is var ascii and >= 0 ? ascii + 1 : -1;
        if (dash < 0) return false;
        var subtypes = card.TypeLine.AsSpan(dash + 1).TrimStart();
        foreach (var word in subtypes.Split(' '))
            if (subtypes[word].SequenceEqual(name)) return true;
        return false;
    }

    public string Render(Affected.AttachedHost node, IRenderer renderer) =>
        node.Attachment == Attachment.Enchanted
            ? node.AnyPermanent ? "enchanted permanent" : "enchanted creature"
            : "equipped creature";
}
