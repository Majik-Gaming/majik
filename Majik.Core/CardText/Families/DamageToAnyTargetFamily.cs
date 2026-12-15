using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>
/// "[name] deals N damage to any target." as the one line of an instant or sorcery (CR 120, 115.4). The parameter is N.
/// </summary>
public sealed class DamageToAnyTargetFamily() : WholeLineFamily("damage-to-any-target", "CR 120.3", "CR 115.4")
{
    private const string Target = "any target";

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && text.EndsWith(" damage to any target.", StringComparison.Ordinal)
        && LineText.IsInstantOrSorcery(card)
        && FixedDamagePhrase.Read(Normalised(text, card), Target) is { Source: OwnName } phrase
            ? new LineReading(Name, phrase.Amount)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        FixedDamagePhrase.IsDigits(reading.Parameters) ? FixedDamagePhrase.Print(OwnName, reading.Parameters, Target) : null;
}
