using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 121.6, 614.6, 616.1, 701.20. Read a draw replacement that lets its controller choose a kind to reveal.</summary>
public sealed class DrawReplacementFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "draw-replacement";
    private const string Prefix = "If you would draw a card, you may instead choose land or nonland and reveal cards from the top "
        + "of your library until you reveal a card of the chosen kind. Put that card into your hand and put all other cards "
        + "revealed this way on the bottom of your library in ";
    private static readonly LineReading Random = new(FamilyName, "random-bottom");
    private static readonly LineReading Chosen = new(FamilyName, "chosen-bottom");

    public DrawReplacementFamily() : base(FamilyName, "CR 121.6", "CR 614.6", "CR 616.1", "CR 701.20") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985700" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["If you would draw a card,", "choose land or nonland"];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        !LineText.HasOneFace(card) || printed.Face is not null ? null : text switch
        {
            Prefix + "a random order." => Random,
            Prefix + "any order." => Chosen,
            _ => null,
        };

    protected override string? PrintLine(LineReading reading) =>
        reading == Random ? Prefix + "a random order." : reading == Chosen ? Prefix + "any order." : null;

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading != Random && reading != Chosen) return null;
        var remainder = reading == Random ? RevealRemainderDestination.RandomBottom : RevealRemainderDestination.ChosenBottom;
        return Seq.Of<AbilityDef>(new DrawReplacementDef(TriggerPlayer.You,
            new EffectDef.RevealToMatch(RevealMatch.ChosenKind, RevealHitDestination.Hand, remainder),
            May: DrawReplacementDef.RevealOrDrawQuestion));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not DrawReplacementDef frame || ReadingOf(frame) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return frame.SourceIn(writer) is { } source ? new AbilitySourceCall($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ReadingOf(ability) is { } reading ? PrintLine(reading) : null;

    private static LineReading? ReadingOf(AbilityDef ability) =>
        ability is DrawReplacementDef
        {
            Whose: TriggerPlayer.You, While: null, May: DrawReplacementDef.RevealOrDrawQuestion,
            Instead: EffectDef.RevealToMatch { Match: RevealMatch.ChosenKind, Hit: RevealHitDestination.Hand } reveal,
        }
            ? reveal.Remainder switch
            {
                RevealRemainderDestination.RandomBottom => Random,
                RevealRemainderDestination.ChosenBottom => Chosen,
                _ => null,
            }
            : null;
}
