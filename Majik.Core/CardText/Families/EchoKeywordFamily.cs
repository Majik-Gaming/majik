using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Echo with a fixed mana or sacrifice price (CR 702.30a). The printed keyword builds the same upkeep and payment
/// records as other upkeep offers, with its own intervening condition.</summary>
public sealed class EchoKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Prefix = "Echo ";
    private const string SacrificePrefix = "Echo—";

    public EchoKeywordFamily() : base("echo", "CR 702.30a", "CR 603.4") =>
        Info = Info with { Item = "Majik-Gaming/majik#4277" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Echo"];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var line = LineText.Bare(text);
        if (line.StartsWith(Prefix, StringComparison.Ordinal) && ManaCostFamily.IsFixedCost(line[Prefix.Length..]))
            return new LineReading(Name, line[Prefix.Length..]);
        if (!line.StartsWith(SacrificePrefix, StringComparison.Ordinal) || !line.EndsWith('.')) return null;
        var price = line[SacrificePrefix.Length..^1];
        return EchoSacrifice(price) is null ? null : new LineReading(Name, price);
    }

    private static CostDef.Sacrifice? EchoSacrifice(string text) =>
        text.StartsWith("Sacrifice ", StringComparison.Ordinal)
        && ResolutionCostWords.Read(text, new Phrase(text), Grammar.Engine.Start()) is CostDef.Sacrifice cost
            ? cost : null;

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Family != Name || reading.Self is not null || reading.Rest is not null) return null;
        if (ManaCostFamily.IsFixedCost(reading.Parameters)) return Prefix + reading.Parameters;
        return EchoSacrifice(reading.Parameters) is not null ? SacrificePrefix + reading.Parameters + "." : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (PrintLine(reading) is null) return null;
        CostDef price = EchoSacrifice(reading.Parameters) is { } sacrifice ? sacrifice : new CostDef.Mana(reading.Parameters);
        return Seq.Of<AbilityDef>(EchoFactory.Frame(price));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef { Effect: EffectDef.MayPay { Form: EffectDef.PaymentForm.Echo } } frame)
            return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
