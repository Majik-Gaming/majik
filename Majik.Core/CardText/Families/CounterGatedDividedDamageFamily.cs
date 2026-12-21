using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Pay a fixed mana cost to divide two damage among one or two targets, with a +1/+1
/// counter required on the source at activation (CR 602.5b, 601.2d, 608.2b).</summary>
public sealed class CounterGatedDividedDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "counter-gated-divided-damage";
    private const string Instruction = ": This creature deals 2 damage divided as you choose among one or two targets."
        + " Activate only if this creature has a +1/+1 counter on it.";
    private static readonly TargetSpec Recipients = TargetSpec.AnyTarget() with { Max = 2 };
    private static readonly EffectDef.DivideDamage Damage = new(0, new QuantityDef.Fixed(2));
    private static readonly TimingDef Timing = TimingDef.Of(ActivationWindow.AnyTime, ActivationLimit.None,
        new ConditionDef.SelfHasCounters(CounterType.PlusOnePlusOne, 1));

    public CounterGatedDividedDamageFamily() : base(FamilyName, "CR 602.5b", "CR 601.2d", "CR 608.2b") =>
        Info = Info with { Item = RiotFamily.Project };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith(Instruction, StringComparison.Ordinal)) return null;
        var cost = bare[..^Instruction.Length];
        return ManaCostFamily.IsFixedCost(cost) ? new LineReading(Name, cost) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && ManaCostFamily.IsFixedCost(reading.Parameters)
            ? reading.Parameters + Instruction : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame(reading.Parameters)) : null;

    private static ActivatedAbilityDef Frame(string cost) =>
        new(Seq.Of<CostDef>(new CostDef.Mana(cost)), Seq.Of(Recipients), Damage, Timing);

    private static string? CostOf(AbilityDef ability) =>
        ability is ActivatedAbilityDef { Costs: [CostDef.Mana mana] } frame
        && ManaCostFamily.IsFixedCost(mana.Cost) && frame == Frame(mana.Cost) ? mana.Cost : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (CostOf(ability) is not { } cost) return null;
        var writer = new DefinitionSourceWriter(cardName);
        writer.Namespaces.UnionWith(["Majik.Core.Counters", "Majik.Core.Targeting"]);
        var effect = Damage.SourceIn(writer);
        return AbilitySourceCall.Needing(
            $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana({DefinitionLiterals.Literal(cost)})),\n"
            + "            Seq.Of(TargetSpec.AnyTarget() with { Max = 2 }),\n"
            + $"            {effect},\n"
            + "            TimingDef.Of(ActivationWindow.AnyTime, ActivationLimit.None, "
            + "new ConditionDef.SelfHasCounters(CounterType.PlusOnePlusOne, 1))))",
            [.. writer.Namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        CostOf(ability) is { } cost ? cost + Instruction : null;
}
