using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.87a. Level up is a mana-paid sorcery-speed activation that puts a level counter on its bearer.</summary>
public sealed class LevelUpFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string Keyword = "Level up";
    private const string Prefix = Keyword + " ";

    public LevelUpFamily() : base("level-up", "CR 702.87a", "CR 711.4") { }

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text.StartsWith(Prefix, StringComparison.Ordinal) && ManaCostFamily.IsFixedCost(text[Prefix.Length..])
            ? new(Name, text[Prefix.Length..]) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: "level-up", Self: null, Rest: null } && ManaCostFamily.IsFixedCost(reading.Parameters)
            ? Prefix + reading.Parameters : null;

    private static ActivatedAbilityDef Activation(string cost) => new(
        Seq.Of<CostDef>(new CostDef.Mana(cost)), default,
        new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.Level, 1), TimingDef.Sorcery);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : Seq.Of<AbilityDef>(Activation(reading.Parameters));

    private static string? CostOf(AbilityDef ability) =>
        ability is ActivatedAbilityDef { Costs: [CostDef.Mana mana], Effect: EffectDef.PutCounters counters }
        && counters.Counter == CounterType.Level && ability == Activation(mana.Cost) ? mana.Cost : null;

    internal static bool IsLevelUp(ActivatedAbilityDef ability) => CostOf(ability) is not null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        CostOf(ability) is { } cost ? Prefix + cost : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        CostOf(ability) is { } cost ? AbilitySourceCall.Needing(
            $"Activated(static costs => costs.Mana({DefinitionLiterals.Literal(cost)}), static _ => {{ }}, "
            + "new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.Level, 1), TimingDef.Sorcery)",
            ["Majik.Core.Counters"]) : null;
}
