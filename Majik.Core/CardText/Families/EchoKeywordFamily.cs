using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Echo with a fixed mana price (CR 702.30a). The printed keyword builds the same upkeep and payment
/// records as other upkeep offers, with its own intervening condition.</summary>
public sealed class EchoKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Prefix = "Echo ";

    public EchoKeywordFamily() : base("echo", "CR 702.30a", "CR 603.4") =>
        Info = Info with { Item = "Majik-Gaming/majik#4277" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
        && LineText.Bare(text) is { } line && line.StartsWith(Prefix, StringComparison.Ordinal)
        && ManaCostFamily.IsFixedCost(line[Prefix.Length..]) ? new LineReading(Name, line[Prefix.Length..]) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && ManaCostFamily.IsFixedCost(reading.Parameters)
            ? Prefix + reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => PrintLine(reading) is not null
        ? Seq.Of<AbilityDef>(EchoFactory.Frame(new CostDef.Mana(reading.Parameters))) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef { Effect: EffectDef.MayPay { Form: EffectDef.PaymentForm.Echo } } frame)
            return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
