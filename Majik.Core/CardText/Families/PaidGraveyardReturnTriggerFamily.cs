using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>An instant's graveyard ability offers one colored mana to return the card when a permanent of a
/// creature subtype enters under its owner's control (CR 113.6m, 118.12, 400.7, 603.6a).</summary>
public sealed class PaidGraveyardReturnTriggerFamily()
    : WholeLineFamily(FamilyName, "CR 113.6m", "CR 118.12", "CR 400.7", "CR 603.6a", "CR 608.2c"), IAbilitySourceWriter
{
    public const string FamilyName = "paid-graveyard-return-trigger";
    private const string Offer = ", you may pay ";
    private const string Return = ". If you do, return this card from your graveyard to your hand.";
    private static readonly ObjectEntersTriggerFamily Entries = new();

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith("Whenever ", StringComparison.Ordinal) || !text.EndsWith(Return, StringComparison.Ordinal)
            || card is not { Faces.Count: 0 } || !LineText.HasOneFace(card) || !LineText.IsA(card, "Instant")
            || text.IndexOf(Offer, StringComparison.Ordinal) is not (> 0 and var payment)) return null;

        var price = text[(payment + Offer.Length)..^Return.Length];
        if (!IsOneColoredMana(price) || LineText.UnconditionalParagraph(card, text) is not { Face: null }
            || Entries.Read(new Phrase(text[..payment], card), Grammar.Engine.Start()) is not { } trigger) return null;

        var frame = new TriggeredAbilityDef(trigger, new EffectDef.PayToReturnSelfFromGraveyard(new CostDef.Mana(price)))
            { FunctionsIn = ZoneType.Graveyard };
        return Reading(frame) is { } reading && PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) => FrameOf(reading) is
        { When: TriggerDef.ObjectEnters trigger, Effect: EffectDef.PayToReturnSelfFromGraveyard payment }
        && ObjectEntersWords.Of(trigger) is { } words
            ? $"Whenever {words}{Offer}{payment.Price.Cost}{Return}" : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is TriggeredAbilityDef frame && Reading(frame) is { } reading ? PrintLine(reading) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef frame || Reading(frame) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    private static LineReading? Reading(TriggeredAbilityDef frame)
    {
        if (frame is not { When: TriggerDef.ObjectEnters { What: ObjectFilter.HasCardSubtype(var subtype) },
            Effect: EffectDef.PayToReturnSelfFromGraveyard payment }) return null;
        var reading = new LineReading(FamilyName, $"{subtype};{payment.Price.Cost}");
        return FrameOf(reading) == frame ? reading : null;
    }

    private static TriggeredAbilityDef? FrameOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
        && reading.Parameters.Split(';') is [var noun, var price] && IsOneColoredMana(price)
        && Enum.TryParse<CardSubtype>(noun, out var subtype) && noun == subtype.ToString()
        && CreatureTypes.IsCreatureType(subtype)
            ? new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(subtype)),
                new EffectDef.PayToReturnSelfFromGraveyard(new CostDef.Mana(price))) { FunctionsIn = ZoneType.Graveyard }
            : null;

    private static bool IsOneColoredMana(string price) => price is "{W}" or "{U}" or "{B}" or "{R}" or "{G}";
}
