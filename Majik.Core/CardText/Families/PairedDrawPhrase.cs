using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"You and target opponent each draw N cards" as one instruction (CR 121.2c).
/// The carrier uses the declared target slot, so losing its only target stops both draws (CR 608.2b).</summary>
internal static class PairedDrawPhrase
{
    internal const string SentenceStart = "You and target opponent each draw ";
    private const string Prefix = "you and target opponent each draw ";

    internal static EffectDef.PlayersDraw? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            && DrawnCards.Read(phrase.Text.AsSpan(Prefix.Length)) is { } count
            ? new(new Drawers.YouAnd(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Opponent()))), count)
            : null;

    internal static string? Render(EffectDef effect, int slot) =>
        effect is EffectDef.PlayersDraw { Who: Drawers.YouAnd { Others: Drawers.Target target }, CountedByDrawer: false } draw
            && target.Slot == slot && DrawnCards.Words(draw.Count) is { } count
            ? Prefix + count
            : null;
}
