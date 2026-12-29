using System.Globalization;
using System.Text.RegularExpressions;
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

    internal override string? WriteGrant(AbilityDef ability) =>
        ability == Frame() ? "CreatureBlockingGrantFamily.Frame()" : null;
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

    internal override string? WriteGrant(AbilityDef ability) =>
        ability == Frame() ? "EquipmentCountBlockingGrantFamily.Frame()" : null;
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

    internal override string? WriteGrant(AbilityDef ability) => ability == Frame() ? "ControllerBlockingGrantFamily.Frame()"
        : ability == Frame(requiresCounter: true) ? "ControllerBlockingGrantFamily.Frame(requiresCounter: true)" : null;
}

/// <summary>CR 301.5, 303.4, 509.1a, 611.3a. One printed ability follows the current host.</summary>
public sealed class AttachedBlockingGrantFamily : BlockingGrantFamily
{
    public const string FamilyName = "attached-blocking-grant";
    private const string Equipment = "Equipped creature can block an additional creature each combat.";
    private const string Aura = "Enchanted creature can block any number of creatures.";
    private static readonly Regex Bonus = new(
        @"^(?<host>Equipped|Enchanted) creature gets (?<power>[+-]\d+)/(?<toughness>[+-]\d+)(?<clause> and|, has vigilance, and) can block an additional creature each combat\.$",
        RegexOptions.CultureInvariant);
    private static readonly Regex BonusParameters = new(
        @"^(?<host>equipped|enchanted);1;(?<power>-?\d+)/(?<toughness>-?\d+)(?<clause>;vigilance)?$",
        RegexOptions.CultureInvariant);

    public AttachedBlockingGrantFamily() : base(FamilyName) { }

    protected override LineReading? ReadLine(string text, CardData.CardEntity? card) => text switch
    {
        Equipment => new(Name, "equipped;1"),
        Aura => new(Name, "enchanted;unlimited"),
        _ => ReadBonus(text),
    };

    protected override string? PrintLine(LineReading reading) => reading.Parameters switch
    {
        "equipped;1" => Equipment,
        "enchanted;unlimited" => Aura,
        _ => ReadStats(BonusParameters.Match(reading.Parameters)) is { } stats
            ? $"{stats.Host} creature gets {Signed(stats.Power)}/{Signed(stats.Toughness)}"
                + (stats.Vigilance ? ", has vigilance, and" : " and") + " can block an additional creature each combat."
            : null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : reading.Parameters switch
        {
            "equipped;1" => Seq.Of<AbilityDef>(Frame()),
            "enchanted;unlimited" => Seq.Of<AbilityDef>(Frame(additional: null)),
            _ => ReadStats(BonusParameters.Match(reading.Parameters)) is { } stats
                ? Seq.Of<AbilityDef>(Frame(power: stats.Power, toughness: stats.Toughness, keyword: stats.Vigilance ? "Vigilance" : null))
                : null,
        };

    private LineReading? ReadBonus(string text)
    {
        if (ReadStats(Bonus.Match(text)) is not { } stats) return null;
        var reading = new LineReading(Name,
            $"{stats.Host.ToLowerInvariant()};1;{DefinitionLiterals.Number(stats.Power)}/{DefinitionLiterals.Number(stats.Toughness)}"
            + (stats.Vigilance ? ";vigilance" : ""));
        return PrintLine(reading) == text ? reading : null;
    }

    private static (string Host, int Power, int Toughness, bool Vigilance)? ReadStats(Match match)
    {
        if (!match.Success || !int.TryParse(match.Groups["power"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power)
            || !int.TryParse(match.Groups["toughness"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var toughness))
            return null;
        var host = match.Groups["host"].Value.ToLowerInvariant() == "enchanted" ? "Enchanted" : "Equipped";
        return (host, power, toughness, match.Groups["clause"].Value.Contains("vigilance", StringComparison.Ordinal));
    }

    private static string Signed(int number) => (number >= 0 ? "+" : "") + DefinitionLiterals.Number(number);

    internal override string? WriteGrant(AbilityDef ability)
    {
        if (ability == Frame()) return "AttachedBlockingGrantFamily.Frame()";
        if (ability == Frame(additional: null)) return "AttachedBlockingGrantFamily.Frame(additional: null)";
        if (ability is not RuleEffects.BlockPermission { AttachedBonus: { } bonus }
            || ability != Frame(power: bonus.Power, toughness: bonus.Toughness, keyword: bonus.Keyword)) return null;
        var keyword = bonus.Keyword is { } word ? DefinitionLiterals.Literal(word) : "null";
        return $"AttachedBlockingGrantFamily.Frame(power: {DefinitionLiterals.Number(bonus.Power)}, "
            + $"toughness: {DefinitionLiterals.Number(bonus.Toughness)}, keyword: {keyword})";
    }

    internal static FrameDef Frame(int? additional = 1, int power = 0, int toughness = 0, string? keyword = null) =>
        RuleEffects.AttachedBlocks(Selector.AttachedToMatching(Creature), additional, power, toughness, keyword);
}

public abstract class BlockingGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    protected static ObjectFilter Creature { get; } = ObjectFilter.Is(CardType.Creature);

    protected BlockingGrantFamily(string name) : base(name, "CR 509.1a", "CR 611.3a") =>
        Info = Info with { Item = "Majik-Gaming/majik#5632" };

    internal abstract string? WriteGrant(AbilityDef ability);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        WriteGrant(ability) is { } frame ? AbilitySourceCall.Needing($"WithAbility({frame})", "Majik.Core.CardText.Families") : null;
}
