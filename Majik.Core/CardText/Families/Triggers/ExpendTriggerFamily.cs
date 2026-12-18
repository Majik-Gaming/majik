using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you expend N" (CR 700.14, 603.2): the cast that takes the mana spent on spells this turn from below
/// N to N or more, N a printed number of at least one. The tally is <c>Player.ManaSpentOnSpellsThisTurn</c>, added from the
/// spell's <c>ManaSpent</c> record as it becomes cast (CR 601.2i).</summary>
public sealed class ExpendTriggerFamily : INodeFamily<TriggerDef.Expend>
{
    private const string Prefix = "Whenever you expend ";

    public string Id => "trigger.expend";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.Expend);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 700.14", "CR 601.2h", "CR 601.2i");

    public TriggerDef.Expend? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var digits = phrase.Text[Prefix.Length..];
        // Printed as digits with no sign or leading zero, so the record renders back to the same words.
        return digits.Length > 0 && digits.All(char.IsAsciiDigit) && digits[0] != '0'
            && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? new TriggerDef.Expend(n) : null;
    }

    public string Render(TriggerDef.Expend node, IRenderer renderer) =>
        Prefix + node.Threshold.ToString(CultureInfo.InvariantCulture);
}
