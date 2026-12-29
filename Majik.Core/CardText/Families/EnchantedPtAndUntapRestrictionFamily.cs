using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A static power and toughness change and an untap restriction share the same enchanted host (CR 502.3, 611.3a).</summary>
public sealed class EnchantedPtAndUntapRestrictionFamily : WholeLineFamily
{
    public EnchantedPtAndUntapRestrictionFamily() : base(FamilyName, "CR 303.4", "CR 502.3", "CR 611.3a") =>
        Info = Info with { Item = "Majik-Gaming/majik#6446" };
    public const string FamilyName = "enchanted-pt-and-untap-restriction";
    private const string Head = "Enchanted creature gets ";
    private const string Tail = " and doesn't untap during its controller's untap step.";
    private static readonly StaticBonusFamily Bonus = new();

    protected override IReadOnlyList<string> RequiredWords { get; } = [Head, Tail];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !StaticRuleSubject.HasAttachmentType(card, "Enchanted creature")
            || !text.StartsWith(Head, StringComparison.Ordinal) || !text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var reading = new LineReading(Name, text[Head.Length..^Tail.Length]);
        return PrintLine(reading) == text ? reading : null;
    }

    private static LineReading Pt(LineReading reading) => new(Bonus.Name, "enchanted " + reading.Parameters);

    protected override string? PrintLine(LineReading reading) => reading is { Self: null, Rest: null }
        && Bonus.TryRender(Pt(reading)) == Head + reading.Parameters + "." ? Head + reading.Parameters + Tail : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => TryRender(reading) is not null
        && Bonus.Define(Pt(reading)) is { } bonus
            ? Seq.Of<AbilityDef>(bonus.Single(), RuleEffects.StaticDoesNotUntap(StaticRuleSubject.Host("Enchanted creature")!))
            : null;
}
