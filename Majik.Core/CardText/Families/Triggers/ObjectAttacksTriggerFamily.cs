using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A single attacking creature subtype the firing controller controls (CR 109.5, 508.3a, 603.2).</summary>
public sealed class ObjectAttacksTriggerFamily : INodeFamily<TriggerDef.ObjectAttacks>
{
    private const string Whenever = "Whenever ";
    private const string Attacks = " attacks";

    public string Id => "trigger.object-attacks";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ObjectAttacks);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 400.7", "CR 508.3a", "CR 603.2", "CR 603.3a");

    public TriggerDef.ObjectAttacks? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.Length <= Whenever.Length + Attacks.Length || !text.StartsWith(Whenever, StringComparison.Ordinal)
            || !text.EndsWith(Attacks, StringComparison.Ordinal))
            return null;
        if (PermanentPhrase.Read(text[Whenever.Length..^Attacks.Length], phrase.Card)
            is not { Whose: TriggerPlayer.You, Another: false } read || !IsCreatureSubtype(read.What)) return null;
        return new TriggerDef.ObjectAttacks(read.What);
    }

    internal static bool IsCreatureSubtype(ObjectFilter what) =>
        what is ObjectFilter.HasCardSubtype(var subtype) && CreatureTypes.IsCreatureType(subtype);

    internal static string? Subject(ObjectFilter what) =>
        PermanentPhrase.Print(new PermanentPhrase(what, TriggerPlayer.You, Another: false));

    public string Render(TriggerDef.ObjectAttacks node, IRenderer renderer) =>
        IsCreatureSubtype(node.What) && Subject(node.What) is { } subject
            ? Whenever + subject + Attacks
            : throw new InvalidOperationException($"{Id} does not write {node}.");
}
