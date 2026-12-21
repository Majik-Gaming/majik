using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A single attacking creature: a creature subtype the firing controller controls, or any player's goaded creature
/// (CR 109.5, 508.3a, 603.2, 701.15).</summary>
public sealed class ObjectAttacksTriggerFamily : INodeFamily<TriggerDef.ObjectAttacks>
{
    private const string Whenever = "Whenever ";
    private const string Attacks = " attacks";
    private const string GoadedCreature = "Whenever a goaded creature attacks";

    private static readonly TriggerDef.ObjectAttacks Goaded =
        new(ObjectFilter.Is(CardType.Creature), TriggerPlayer.APlayer, Goaded: true);

    public string Id => "trigger.object-attacks";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ObjectAttacks);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 400.7", "CR 508.3a", "CR 603.2", "CR 603.3a", "CR 701.15");

    public TriggerDef.ObjectAttacks? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == GoadedCreature) return Goaded;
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

    public string Render(TriggerDef.ObjectAttacks node, IRenderer renderer)
    {
        if (node == Goaded) return GoadedCreature;
        return node is { Whose: TriggerPlayer.You, Goaded: false } && IsCreatureSubtype(node.What) && Subject(node.What) is { } subject
            ? Whenever + subject + Attacks
            : throw new InvalidOperationException($"{Id} does not write {node}.");
    }
}
