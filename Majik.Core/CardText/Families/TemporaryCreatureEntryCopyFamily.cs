using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// CR 614.12, 707.5, 707.9. An artifact may enter as a copy of any creature on the battlefield until end of turn,
/// with haste among its copiable values. The source name identifies the replacement if the line itself is copied.
/// </summary>
public sealed class TemporaryCreatureEntryCopyFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "temporary-creature-entry-copy";
    private const string Parameters = "creature;end-of-turn;haste";
    private const string Haste = "Haste";

    public TemporaryCreatureEntryCopyFamily() : base(FamilyName,
        "CR 400.7", "CR 514.2", "CR 614.12", "CR 616.1c", "CR 707.2", "CR 707.5", "CR 707.9") =>
        Info = Info with { Item = "Majik-Gaming/majik#5223" };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == EntersAsCopyBinder.TemporaryCreatureCopyLine && card is not null && EntersAsCopyBinder.IsOwnTemporaryCreatureCopy(card)
            ? new LineReading(Name, Parameters, card.Name)
            : null;

    protected override string? SelfOf(CardEntity? card) => card?.Name;

    public override LineReading? Uncite(string citation, CardEntity? card = null) =>
        card is not null && EntersAsCopyBinder.IsOwnTemporaryCreatureCopy(card) ? base.Uncite(citation, card) : null;

    protected override string? PrintLine(LineReading reading) => OriginOf(reading) is not null
        ? EntersAsCopyBinder.TemporaryCreatureCopyLine : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => OriginOf(reading) is { } origin
        ? Seq.Of<AbilityDef>(new TemporaryCreatureEntryCopyDef(origin, new AbilityDef.Keyword(Haste))) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TemporaryCreatureEntryCopyDef { AddedKeyword: { Name: Haste, Value: null } } frame
        && frame.Origin == cardName
            ? AbilitySourceCall.Needing("WithAbility(new TemporaryCreatureEntryCopyDef(CardName, new AbilityDef.Keyword(\"Haste\")))",
                "Majik.Core.Layers")
            : null;

    private static string? OriginOf(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Parameters, Self.Length: > 0, Rest: null } ? reading.Self : null;
}
