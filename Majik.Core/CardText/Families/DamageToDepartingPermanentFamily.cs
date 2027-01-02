using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed class DamageToDepartingPermanentFamily : INodeFamily<ConditionDef.DamageToDepartingPermanent>
{
    private const string Received = " or more damage was dealt to it this turn";
    private const string Dealt = " dealt damage to it this turn";

    public string Id => "condition.damage-to-departing-permanent";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.DamageToDepartingPermanent);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 120.3", "CR 400.7", "CR 603.4", "CR 603.10a");

    public ConditionDef.DamageToDepartingPermanent? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (HasReceivedDamageWording(text)
            && int.TryParse(text.AsSpan(0, text.Length - Received.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out var amount) && amount > 0)
            return new(amount);

        return DealerOf(text, phrase.Card) is { } dealer ? new(1, dealer) : null;
    }

    internal static bool HasReceivedDamageWording(string text) =>
        text.Length > Received.Length && char.IsAsciiDigit(text[0]) && text.EndsWith(Received, StringComparison.Ordinal);

    internal static string? DealerOf(string text, CardEntity? card)
    {
        if (!text.EndsWith(Dealt, StringComparison.Ordinal)) return null;
        var dealer = text[..^Dealt.Length];
        return dealer.Length > 0 && char.IsUpper(dealer[0])
            && card is not null && !dealer.StartsWith("This ", StringComparison.Ordinal) && SelfReference.IsWholeReference(dealer, card) ? dealer : null;
    }

    public string Render(ConditionDef.DamageToDepartingPermanent node, IRenderer renderer) =>
        node.Dealer is { } dealer ? dealer + Dealt : node.AtLeast.ToString(CultureInfo.InvariantCulture) + Received;
}
