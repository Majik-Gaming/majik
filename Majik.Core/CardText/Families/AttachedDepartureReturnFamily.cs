using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>An Aura's return of the permanent it enchanted (CR 303.4, 400.7e, 603.6c, 603.10a, 700.4): "When enchanted
/// [creature|land] dies, return that card to its owner's hand." and "When enchanted artifact is put into a graveyard,
/// return that card to its owner's hand.".</summary>
public sealed partial class AttachedDepartureReturnFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attached-departure-return";

    [GeneratedRegex(@"\AWhen enchanted (?<host>creature dies|land dies|artifact is put into a graveyard), return that card to its owner's hand\.\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public AttachedDepartureReturnFamily()
        : base(FamilyName, "CR 303.4", "CR 400.7e", "CR 603.6c", "CR 603.10a", "CR 700.4") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362027400" };

    protected override IReadOnlyList<string> RequiredWords => [", return that card to its owner's hand."];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || card.Layout is not ("normal" or null)
            || !LineText.HasOneFace(card) || Printed().Match(LineText.Bare(text)) is not { Success: true } match) return null;
        return TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Aura)
            ? new LineReading(Name, match.Groups["host"].Value) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Frame(reading) is not null ? $"When enchanted {reading.Parameters}, return that card to its owner's hand." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static TriggeredAbilityDef? Frame(LineReading reading) =>
        reading is not { Family: FamilyName, Self: null, Rest: null } ? null : reading.Parameters switch
        {
            "creature dies" => Returns(CardType.Creature, DepartureEvent.Dies),
            "land dies" => Returns(CardType.Land, DepartureEvent.Dies),
            "artifact is put into a graveyard" => Returns(CardType.Artifact, DepartureEvent.PutIntoGraveyard),
            _ => null,
        };

    private static TriggeredAbilityDef Returns(CardType host, DepartureEvent to) => new(
        new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Is(host), to)
        {
            Host = new Affected.AttachedHost(Attachment.Enchanted),
            SaysWhen = true,
        },
        new EffectDef.ReturnDepartedObjectToHand());

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        foreach (var (words, host, departure) in new[]
        {
            ("creature dies", "Creature", "Dies"), ("land dies", "Land", "Dies"),
            ("artifact is put into a graveyard", "Artifact", "PutIntoGraveyard"),
        })
            if (ability.Equals(Frame(new LineReading(FamilyName, words))))
                return AbilitySourceCall.Needing(
                    "WithAbility(new TriggeredAbilityDef(new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer,\n"
                    + $"            ObjectFilter.Is(CardType.{host}), DepartureEvent.{departure})\n"
                    + "            { Host = new Affected.AttachedHost(Attachment.Enchanted), SaysWhen = true },\n"
                    + "            new EffectDef.ReturnDepartedObjectToHand()))",
                    "Majik.Core.Cards.Types", "Majik.Core.Targeting");
        return null;
    }
}
