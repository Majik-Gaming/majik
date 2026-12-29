using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>An entry ability ties the exact creature it returns to the source's next departure (CR 400.7, 603.4, 603.7a–e).</summary>
public sealed class ReanimationAuraFamily : WholeLineFamily, IAbilitySourceWriter
{
    public ReanimationAuraFamily() : base(FamilyName, "CR 303.4c", "CR 400.7", "CR 603.4", "CR 603.7") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360756499" };
    public const string FamilyName = "reanimation-aura";
    private const string Enchanted = "enchanted";
    private const string EnchantedTapped = "enchanted-tapped";
    private const string Targeted = "targeted";
    internal const string ReturnTarget = "target creature card from a graveyard";

    protected override IReadOnlyList<string> RequiredWords { get; } =
        ["enters, if it's on the battlefield, ", "leaves the battlefield, that creature's controller sacrifices it."];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || card.Faces.Count != 0 || !LineText.IsA(card, "Enchantment")) return null;
        var types = TypeLineParser.Parse(card.TypeLine);
        var normalized = Normalised(text, card);
        if (!types.Subtypes.Contains(CardSubtype.Aura))
            return normalized == Paragraph(Targeted) ? new(Name, Targeted) : null;
        if (normalized == Paragraph(Enchanted)) return new(Name, Enchanted);
        return normalized == Paragraph(EnchantedTapped) ? new(Name, EnchantedTapped) : null;
    }

    private static string? Paragraph(string form)
    {
        const string head = "When ~ enters, if it's on the battlefield, ";
        const string tail = " under your control and attach ~ to it. When ~ leaves the battlefield, that creature's controller sacrifices it.";
        const string enchant = "enchant creature put onto the battlefield with ~.";
        const string changes = "it loses \"enchant creature card in a graveyard\" and gains \"";
        return form switch
        {
            Enchanted => head + changes + enchant + "\" Return enchanted creature card to the battlefield" + tail,
            EnchantedTapped => head + changes + enchant + "\" Put enchanted creature card onto the battlefield tapped" + tail,
            Targeted => head + "it becomes an Aura with \"" + enchant + "\" Put " + ReturnTarget + " onto the battlefield" + tail,
            _ => null,
        };
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } ? Paragraph(reading.Parameters) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => PrintLine(reading) is not null
        ? Seq.Of<AbilityDef>(Frame(reading.Parameters == EnchantedTapped, reading.Parameters == Targeted))
        : null;

    internal static TriggeredAbilityDef Frame(bool tapped, bool targeted) => new(
        new TriggerDef.EntersSelf(targeted ? "this enchantment" : "this Aura"),
        new EffectDef.ReanimateAndAttach(tapped, targeted ? 0 : null),
        targeted ? Seq.Of(new TargetSpec(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Is(CardType.Creature)),
            1, 1, TargetRules.None) { Description = ReturnTarget }) : default)
        { If = new ConditionDef.SourceInZone(ZoneType.Battlefield) };

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => Form(ability) is { } form ? Paragraph(form) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => Form(ability) switch
    {
        Enchanted => Write("tapped: false, targeted: false"),
        EnchantedTapped => Write("tapped: true, targeted: false"),
        Targeted => Write("tapped: false, targeted: true"),
        _ => null,
    };

    private static AbilitySourceCall Write(string arguments) => AbilitySourceCall.Needing(
        $"WithAbility(ReanimationAuraFamily.Frame({arguments}))", "Majik.Core.CardText.Families");

    private static string? Form(AbilityDef ability) => ability switch
    {
        TriggeredAbilityDef { Effect: EffectDef.ReanimateAndAttach { Tapped: var tapped, TargetSlot: var slot } }
            when ability == Frame(tapped, slot is not null)
            => slot is not null ? Targeted : tapped ? EnchantedTapped : Enchanted,
        _ => null,
    };
}
