using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A live maximum of one blocker for each controlled creature at or above the printed power.</summary>
public sealed class PowerGatedMaxBlockersFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "power-gated-max-blockers";
    private const string Subject = "Each creature you control ";
    private const string Limit = " can't be blocked by more than one creature.";

    public PowerGatedMaxBlockersFamily() : base(FamilyName, "CR 109.5", "CR 509.1b", "CR 611.3a", "CR 613.11") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348753571" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (text.Length <= Subject.Length + Limit.Length
            || !text.StartsWith(Subject, StringComparison.Ordinal) || !text.EndsWith(Limit, StringComparison.Ordinal)
            || card is not { Layout: "normal", Faces.Count: 0 } || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")
            || printed.Face is not null) return null;
        var bound = PermanentPhrase.ReadPower(text[Subject.Length..^Limit.Length]);
        return bound is ObjectFilter.PowerCompared { AtLeast: true } power
            ? new LineReading(Name, DefinitionLiterals.Number(power.Value)) : null;
    }

    private static ObjectFilter.PowerCompared? Power(LineReading reading) =>
        reading.Family == FamilyName && reading.Self is null && reading.Rest is null
            ? PermanentPhrase.ReadPower($"with power {reading.Parameters} or greater") as ObjectFilter.PowerCompared : null;

    protected override string? PrintLine(LineReading reading) =>
        Power(reading) is { } power ? Subject + PermanentPhrase.PowerWords(power) + Limit : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => Power(reading) is { } power
        ? Seq.Of<AbilityDef>(RuleEffects.StaticMaxBlockers(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & power), 1)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not RuleEffects.StaticCombatRule
            {
                Characteristics.Count: 0, Changes: [RuleChange.MaxBlockers { Count: 1 }], Affects: ZoneSelector
                {
                    Zone: ZoneType.Battlefield,
                    Filter: ObjectFilter.And
                    {
                        A: ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Creature }, B: ObjectFilter.ControlledByYou },
                        B: ObjectFilter.PowerCompared { AtLeast: true, Value: >= 0 },
                    },
                } affected,
            }) return null;
        var writer = new DefinitionSourceWriter(cardName);
        writer.Namespaces.Add("Majik.Core.Effects");
        return writer.Filter(affected.Filter) is { } filter
            ? AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticMaxBlockers(Selector.Permanents({filter}), 1))", [.. writer.Namespaces])
            : null;
    }
}
