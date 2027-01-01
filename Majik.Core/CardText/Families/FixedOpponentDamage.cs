using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"[This source] deals N damage to each opponent" (CR 120.4, 608.2h).</summary>
internal static class FixedOpponentDamage
{
    private const string Deals = " deals ";
    internal const string Opponents = " damage to each opponent";

    internal static EffectDef.DealDamage? Read(Phrase phrase)
    {
        var text = phrase.Text;
        if (!text.EndsWith(Opponents, StringComparison.Ordinal)) return null;
        var separator = text.IndexOf(Deals, StringComparison.Ordinal);
        if (separator <= 0 || separator + Deals.Length >= text.Length - Opponents.Length) return null;
        var self = text[..separator];
        var number = text[(separator + Deals.Length)..^Opponents.Length];
        return number[0] != '0' && number.All(char.IsAsciiDigit)
            && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            && Names(self, phrase)
            ? new(DamagedPlayers.Opponents, QuantityDef.Of(amount)) { PrintedSource = self }
            : null;
    }

    // "it", "he" and "she" are the source only after the source's own event (CR 603.2, 608.2h).
    private static bool Names(string self, Phrase phrase) => self is "it" or "he" or "she"
        ? phrase.Referent is Referent.Source or Referent.DepartedSource : SelfReference.IsWholeReference(self, phrase.Card);

    internal static bool HasShape(EffectDef effect) => effect is EffectDef.DealDamage
    {
        Recipient: null, Dealer: null, Players: DamagedPlayers.Opponents, TrampleExcessToController: false,
        Amount: QuantityDef.Fixed { Value: > 0 }, PrintedSource.Length: > 0,
    };

    internal static string? Render(EffectDef effect) => HasShape(effect)
        && effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed amount } damage
        ? damage.PrintedSource + Deals + amount.Value.ToString(CultureInfo.InvariantCulture) + Opponents
        : null;
}
