using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>CR 603.6a and 119.3. A one-face permanent's own entry triggers a fixed life gain.</summary>
public sealed class EntersGainLifeFamily : WholeLineFamily, IAbilitySourceWriter
{
    private static readonly Regex Shape = new(@"^When ~ enters, you gain ([1-9][0-9]?) life\.$", RegexOptions.CultureInvariant);
    private static readonly Regex Parameters = new(@"^[1-9][0-9]?\z", RegexOptions.CultureInvariant);

    public EntersGainLifeFamily() : base("enters-gain-life", "CR 603.6a", "CR 119.3")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5905", Partitions = ["1", "more than 1"] };
    }

    private static readonly string[] Required = [" enters, you gain "];

    protected override IReadOnlyList<string> RequiredWords => Required;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        return Shape.Match(Normalised(LineText.Bare(text), card)) is { Success: true } match
            ? new LineReading(Name, match.Groups[1].Value, OwnName)
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self == OwnName && Parameters.IsMatch(reading.Parameters)
            ? $"When {OwnName} enters, you gain {reading.Parameters} life."
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : OwnName;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : Seq.Of<AbilityDef>(Ability(reading));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef
        { When: TriggerDef.EntersSelf { PrintedReference: null }, Optional: false, If: null, Word: null, Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed amount }, Targets.Count: 0 }
            ? new AbilitySourceCall("WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife("
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(amount.Value)}))))")
            : null;

    /// <summary>The existing enters frame with the life-gain instruction.</summary>
    public static TriggeredAbilityDef Ability(LineReading reading) => new(new TriggerDef.EntersSelf(),
        new EffectDef.GainLife(new QuantityDef.Fixed(int.Parse(reading.Parameters, CultureInfo.InvariantCulture))));
}
