using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Remove counters from the source to give that same object a regeneration shield (CR 118.3, 122.5, 701.19a).</summary>
public sealed class CounterRegenerationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "counter-regeneration";
    private const string Verb = ": Regenerate ";

    public CounterRegenerationFamily() : base(FamilyName, "CR 118.3", "CR 122.5", "CR 400.7", "CR 701.19a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462103" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Remove ", Verb];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        var line = LineText.Bare(text);
        var split = line.IndexOf(Verb, StringComparison.Ordinal);
        if (split <= 0 || !line.EndsWith('.')) return null;
        var subject = line[(split + Verb.Length)..^1];
        return (subject == "it" || SelfReference.IsWholeReference(subject, card))
            && ReadCost(line[..split], card) is not null
                ? new LineReading(Name, line[..split], Self: subject) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: { } subject, Rest: null } && PrintedCost(reading) is not null
            ? $"{reading.Parameters}{Verb}{subject}." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading.Self is { } subject && PrintedCost(reading) is { } cost
            ? Seq.Of<AbilityDef>(new ActivatedAbilityDef(Seq.Of<CostDef>(cost), default,
                new EffectDef.Regenerate(RegenerateEffectFamily.Self(subject)), TimingDef.AnyTime)) : null;

    private static CostDef.RemoveCounters? PrintedCost(LineReading reading)
    {
        const string from = " from ";
        var split = reading.Parameters.LastIndexOf(from, StringComparison.Ordinal);
        if (split <= 0 || reading.Parameters.Length <= split + from.Length) return null;
        var source = reading.Parameters[(split + from.Length)..];
        if (reading.Self != "it" && reading.Self != source) return null;
        return ReadCost(reading.Parameters, new CardEntity { Name = source, TypeLine = "Creature" });
    }

    private static CostDef.RemoveCounters? ReadCost(string cost, CardEntity card) =>
        Grammar.Engine.Start(card).Read<CostDef.RemoveCounters>(NodeKind.Cost, new Phrase(cost, card));

    private static (CostDef.RemoveCounters Cost, Affected.ThisObject Self)? PartsOf(AbilityDef ability)
    {
        if (ability is not ActivatedAbilityDef { Costs: [CostDef.RemoveCounters cost], Targets.Count: 0,
                Effect: EffectDef.Regenerate { Who: Affected.ThisObject self }, ActivatedFrom: null, CostsLess: null,
                FlavorWord: null, Boast: false, MaxSpeed: false, SourceParagraph: null } frame
            || frame.Timing != TimingDef.AnyTime) return null;
        var subject = self.PrintedReference ?? "this creature";
        return (subject == "it" || subject == cost.PrintedReference)
            && PutCountersEffectFamily.PrintCounter(cost.Counter, cost.Count, onSource: true) is not null
            ? (cost, self) : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability)
    {
        if (PartsOf(ability) is not { } parts) return null;
        var grammar = Grammar.Engine.Start();
        return $"{grammar.Render(NodeKind.Cost, parts.Cost)}: "
            + $"{grammar.Render(NodeKind.Effect, new EffectDef.Regenerate(parts.Self))}.";
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (PartsOf(ability) is not { } parts) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return ActivationCostSource.Write(parts.Cost, cardName, writer.Namespaces) is { } payment
            && parts.Self.SourceIn(writer) is { } subject
                ? AbilitySourceCall.Needing($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({payment}), default, "
                    + $"new EffectDef.Regenerate({subject}), TimingDef.AnyTime))", [.. writer.Namespaces])
                : null;
    }
}
