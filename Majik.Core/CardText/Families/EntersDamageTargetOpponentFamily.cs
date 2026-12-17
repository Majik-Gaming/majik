using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// CR 603.6a, 115.1d and 120.3. A single-face land's own entry triggers fixed damage to one target opponent.
/// Reads a complete unconditional paragraph. The subtype of the land does not affect the reading.
/// </summary>
public sealed class EntersDamageTargetOpponentFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Land = "land";
    private const string Entry = "When this land enters, ";
    private const string Target = "target opponent";

    public EntersDamageTargetOpponentFamily() : base("enters-damage-target-opponent", "CR 603.6a", "CR 115.1d", "CR 120.3")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#6489" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text.StartsWith(Entry, StringComparison.Ordinal)
        && card is not null && LineText.HasOneFace(card) && LineText.IsA(card, "Land")
        && FixedDamagePhrase.Read(text[Entry.Length..], Target) is { Source: "it" } phrase
        && PositiveAmount(phrase.Amount) is not null && LineText.UnconditionalParagraph(card, text) is not null
            ? new LineReading(Name, phrase.Amount, Land)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: Land, Rest: null } && PositiveAmount(reading.Parameters) is not null
            ? Entry + FixedDamagePhrase.Print("it", reading.Parameters, Target)
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : Land;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null && PositiveAmount(reading.Parameters) is { } amount
            ? Seq.Of<AbilityDef>(Frame(amount))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef { Effect: EffectDef.DealDamage { Amount: QuantityDef.Fixed { Value: > 0 } amount } }
        && ability == Frame(amount.Value)
            ? AbilitySourceCall.Needing("WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), "
                + $"new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed({DefinitionLiterals.Number(amount.Value)})), "
                + "Seq.Of(TargetSpec.Opponent())))", "Majik.Core.Targeting")
            : null;

    private static TriggeredAbilityDef Frame(int amount) => new(new TriggerDef.EntersSelf(),
        new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)),
        Seq.Of(TargetSpec.Opponent()));

    private static int? PositiveAmount(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && amount > 0 && text == DefinitionLiterals.Number(amount) ? amount : null;
}
