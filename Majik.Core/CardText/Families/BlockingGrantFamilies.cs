using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 509.1a, 611.3a. A static condition on the object that can block.</summary>
public sealed class CreatureBlockingGrantFamily : BlockingGrantFamily
{
    public const string FamilyName = "creature-blocking-grant";
    private const string Line = "As long as this artifact is a creature, it can block an additional creature each combat.";

    public CreatureBlockingGrantFamily() : base(FamilyName) { }

    protected override LineReading? ReadLine(string text, CardData.CardEntity? card) =>
        text == Line ? new(Name, "1") : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters == "1" ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame()) : null;

    internal static FrameDef Frame() =>
        RuleEffects.AdditionalBlocks(Selector.SourceMatching(Creature), 1);
}

/// <summary>CR 301.5, 509.1a, 611.3a. Count Equipment currently attached to this creature.</summary>
public sealed class EquipmentCountBlockingGrantFamily : BlockingGrantFamily
{
    public const string FamilyName = "equipment-count-blocking-grant";
    private const string Line = "This creature can block an additional creature each combat for each Equipment attached to this creature.";

    public EquipmentCountBlockingGrantFamily() : base(FamilyName) { }

    protected override LineReading? ReadLine(string text, CardData.CardEntity? card) =>
        text == Line ? new(Name, "equipment") : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters == "equipment" ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame()) : null;

    internal static FrameDef Frame() => RuleEffects.AdditionalBlocks(Selector.Source,
        Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardSubtype.Equipment) & ObjectFilter.AttachedToSource)));
}

/// <summary>CR 109.5, 509.1a, 611.3a. The grant follows the source's controller.</summary>
public sealed class ControllerBlockingGrantFamily : BlockingGrantFamily
{
    public const string FamilyName = "controller-blocking-grant";
    private const string All = "Each creature you control can block an additional creature each combat.";
    private const string Counted = "Each creature you control with a +1/+1 counter on it can block an additional creature each combat.";
    internal static ObjectFilter YourCreatures { get; } = Creature & ObjectFilter.YouControl;

    public ControllerBlockingGrantFamily() : base(FamilyName) { }

    protected override LineReading? ReadLine(string text, CardData.CardEntity? card) => text switch
    {
        All => new(Name, "all"),
        Counted => new(Name, "counter"),
        _ => null,
    };

    protected override string? PrintLine(LineReading reading) => reading.Parameters switch
    {
        "all" => All,
        "counter" => Counted,
        _ => null,
    };

    internal static FrameDef Frame(bool requiresCounter = false) =>
        RuleEffects.AdditionalBlocks(Selector.Permanents(requiresCounter
            ? YourCreatures & ObjectFilter.HasCounters(CounterType.PlusOnePlusOne)
            : YourCreatures), 1);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame(reading.Parameters == "counter")) : null;
}

/// <summary>CR 301.5, 303.4, 509.1a, 611.3a. One printed ability follows the current host.</summary>
public sealed class AttachedBlockingGrantFamily : BlockingGrantFamily
{
    public const string FamilyName = "attached-blocking-grant";
    private const string Equipment = "Equipped creature can block an additional creature each combat.";
    private const string Shield = "Equipped creature gets +0/+3 and can block an additional creature each combat.";
    private const string Aura = "Enchanted creature can block any number of creatures.";
    private const string Blessing = "Enchanted creature gets +2/+2, has vigilance, and can block an additional creature each combat.";

    public AttachedBlockingGrantFamily() : base(FamilyName) { }

    protected override LineReading? ReadLine(string text, CardData.CardEntity? card) => text switch
    {
        Equipment => new(Name, "equipped;1"),
        Shield => new(Name, "equipped;1;0/3"),
        Aura => new(Name, "enchanted;unlimited"),
        Blessing => new(Name, "enchanted;1;2/2;vigilance"),
        _ => null,
    };

    protected override string? PrintLine(LineReading reading) => reading.Parameters switch
    {
        "equipped;1" => Equipment,
        "equipped;1;0/3" => Shield,
        "enchanted;unlimited" => Aura,
        "enchanted;1;2/2;vigilance" => Blessing,
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) switch
        {
            Equipment => Seq.Of<AbilityDef>(Frame()),
            Shield => Seq.Of<AbilityDef>(Frame(toughness: 3)),
            Aura => Seq.Of<AbilityDef>(Frame(additional: null)),
            Blessing => Seq.Of<AbilityDef>(Frame(power: 2, toughness: 2, keyword: "Vigilance")),
            _ => null,
        };

    internal static FrameDef Frame(int? additional = 1, int power = 0, int toughness = 0, string? keyword = null) =>
        RuleEffects.AttachedBlocks(Selector.AttachedToMatching(Creature), additional, power, toughness, keyword);
}

public abstract class BlockingGrantFamily : WholeLineFamily
{
    protected static ObjectFilter Creature { get; } = ObjectFilter.Is(CardType.Creature);

    protected BlockingGrantFamily(string name) : base(name, "CR 509.1a", "CR 611.3a") =>
        Info = Info with { Item = "Majik-Gaming/majik#5632" };
}
