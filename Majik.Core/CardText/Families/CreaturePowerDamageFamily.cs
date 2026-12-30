using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A spell instruction where a targeted creature you control deals its power in damage to a second target.
/// Each slot must still be legal (CR 608.2b).
/// The creature deals the damage using its current power, without a return hit (CR 120.7, 120.8, 208.3, 608.2h).
/// The excess partition sends damage beyond lethal to the recipient's controller when the dealer has trample (CR 120.4a).
/// </summary>
public sealed class CreaturePowerDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "creature-power-damage";
    private const string Dealer = "target creature you control";
    private const string PrintedDealer = "Target creature you control";
    internal const string RecipientPartition = "recipient";
    private const string RecipientParameter = RecipientPartition + ";";
    private const string ExcessClause = " If the creature you control has trample, excess damage is dealt to that creature's controller instead.";
    internal const string CreatureOrPlaneswalker = "creature-or-planeswalker";
    internal const string TrampleExcess = "creature-trample-excess";
    private static readonly LineReading Plain = new(FamilyName, CreatureOrPlaneswalker);
    private static readonly LineReading Excess = new(FamilyName, TrampleExcess);
    private static readonly Lazy<SpellDef> PlainFrame = new(() => Frame(TargetSpec.CreatureOrPlaneswalkerYouDontControl, false));
    private static readonly Lazy<SpellDef> ExcessFrame = new(() => Frame(TargetSpec.CreaturePermanentYouDontControl, true));

    public CreaturePowerDamageFamily() : base(FamilyName, "CR 115.1a", "CR 120.4a", "CR 120.7", "CR 120.8", "CR 208.3",
        "CR 601.2c", "CR 608.2b", "CR 608.2h", "CR 707.10") =>
        Info = Info with { Item = "Majik-Gaming/majik#6403", Form = ProofForm.Scenarios,
            Partitions = [CreatureOrPlaneswalker, TrampleExcess, RecipientPartition] };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(PrintedDealer + SourceDamagePhrase.Deals + SourceDamagePhrase.ObjectDamage, StringComparison.Ordinal)
            || card is null || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
            || LineText.UnconditionalParagraph(card, text) is not { Face: null }) return null;

        if (text == PrintLine(Plain)) return Plain;
        if (text == PrintLine(Excess)) return Excess;
        if (!text.EndsWith('.') || SourceDamagePhrase.Read(text[..^1], sourcePower: true, targetSlot: 0) is not
            { Source: PrintedDealer, Amount: QuantityDef.TargetPower { Slot: 0, SaysThatCreature: false }, Recipient: var words }
            || ReadRecipient(words) is null) return null;
        return new(FamilyName, RecipientParameter + words);
    }

    internal string PartitionOf(LineReading reading) =>
        reading.Parameters.StartsWith(RecipientParameter, StringComparison.Ordinal) ? RecipientPartition : reading.Parameters;

    protected override string? PrintLine(LineReading reading)
    {
        if (RecipientOf(reading) is not { } recipient) return null;
        var sentence = SourceDamagePhrase.Print(PrintedDealer, new QuantityDef.TargetPower(0), recipient.Description,
            sourcePower: true) + ".";
        return reading == Excess ? sentence + ExcessClause : sentence;
    }

    private static TargetSpec? RecipientOf(LineReading reading) =>
        reading == Plain ? TargetSpec.CreatureOrPlaneswalkerYouDontControl
        : reading == Excess ? TargetSpec.CreaturePermanentYouDontControl
        : reading.Parameters.StartsWith(RecipientParameter, StringComparison.Ordinal)
            ? ReadRecipient(reading.Parameters[RecipientParameter.Length..]) : null;

    private static TargetSpec? ReadRecipient(string words)
    {
        var grammar = Grammar.Engine.Start();
        var target = SourceDamagePhrase.TargetOf(words, null, grammar, upToOne: false);
        if (target is not { Min: 1, Max: 1 } || target.Description != words) return null;
        // "Another" excludes the dealer slot rather than the spell (CR 115.3).
        return target.Rules.NotItsSource
            ? target with { Rules = target.Rules with { NotItsSource = false, DistinctFromRequest = 0 } }
            : target;
    }

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading == Plain ? PlainFrame.Value : reading == Excess ? ExcessFrame.Value
        : RecipientOf(reading) is { } recipient ? Frame(recipient, false) : null;

    private static SpellDef Frame(TargetSpec recipient, bool trampleExcess)
    {
        var grammar = Grammar.Engine.Start();
        var dealer = grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(Dealer))!;
        return new(Seq.Of(dealer, recipient), new EffectDef.DealDamage(new Affected.Target(1),
            ObjectAmountWords.Read(ObjectAmountWords.ItsPower, targetSlot: 0)!, new Affected.Target(0))
            { TrampleExcessToController = trampleExcess });
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Effect is not EffectDef.DealDamage { Amount: QuantityDef.TargetPower } damage ||
            spell.Targets is not [_, var target] ||
            (damage.TrampleExcessToController
                ? spell != ExcessFrame.Value
                : ReadRecipient(target.Description) is not { } supported || spell != Frame(supported, false)) ||
            TargetSpecSource.TryWrite(spell.Targets[0]) is not { } dealer ||
            TargetSpecSource.TryWrite(spell.Targets[1]) is not { } recipient) return null;

        var writer = new DefinitionSourceWriter(cardName);
        var effect = $"new EffectDef.DealDamage({damage.Recipient!.SourceIn(writer)}, "
            + $"{damage.Amount.SourceIn(writer)}, {damage.Dealer!.SourceIn(writer)})";
        if (damage.TrampleExcessToController) effect += " { TrampleExcessToController = true }";
        return AbilitySourceCall.Needing(
            $"Spell(static targets => targets.Target({dealer}).Target({recipient}),\n            {effect})",
            "Majik.Core.Targeting", "Majik.Core.CardText.Families", "Majik.Core.Cards.Types");
    }
}
