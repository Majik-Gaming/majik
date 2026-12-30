using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"You may exert this creature as it attacks. When you do, ..." and the same "if this creature hasn't been
/// exerted this turn" (CR 701.43d, 508.1g): the linked ability's instruction is read by the shared trigger rows. A bare
/// exert line is the keyword family's.</summary>
public sealed class ExertAsItAttacksFamily : WholeLineFamily
{
    public const string FamilyName = "exert-as-it-attacks";

    // The linked ability names no event: only what the permanent and the player who paid give it (CR 603.12).
    private const TriggerOffer FromTheCost =
        TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.It; // "it" is this creature.

    private const string Once = "once; ";

    public ExertAsItAttacksFamily() : base(FamilyName, "CR 508.1g", "CR 603.12", "CR 607.2h", "CR 701.43d") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349015832" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" as it attacks. When you do, "];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || !LineText.IsA(card, "Creature") || !text.EndsWith('.')) return null;
        var once = text.StartsWith(ExertAsItAttacksDef.OncePerTurn, StringComparison.Ordinal);
        var open = once ? ExertAsItAttacksDef.OncePerTurn : ExertAsItAttacksDef.Open;
        if (!text.StartsWith(open, StringComparison.Ordinal)) return null;
        var instruction = text[open.Length..^1];
        return Linked(card, instruction) is null ? null : new LineReading(FamilyName, (once ? Once : "") + instruction);
    }

    // Card records separate citations with commas, so those of the instruction are written %2C.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    // A citation alone names no card: its instruction is read as a creature's own words.
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card) is { } reading
        && Linked(card ?? TriggeredLineFamily.Host("this creature"), Parts(reading).Instruction) is not null ? reading : null;

    protected override string? PrintLine(LineReading reading)
    {
        var (instruction, once) = Parts(reading);
        return (once ? ExertAsItAttacksDef.OncePerTurn : ExertAsItAttacksDef.Open) + instruction + ".";
    }

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading)
    {
        var (instruction, once) = Parts(reading);
        return Linked(card, instruction) is { } linked
            ? Seq.Of<AbilityDef>(new ExertAsItAttacksDef(linked, once)) : null;
    }

    private static (string Instruction, bool Once) Parts(LineReading reading) =>
        reading.Parameters.StartsWith(Once, StringComparison.Ordinal)
            ? (reading.Parameters[Once.Length..], true) : (reading.Parameters, false);

    // The instruction as an attack trigger of this creature reads it, then as the reflexive ability it is.
    private static TriggeredAbilityDef? Linked(CardEntity card, string instruction)
    {
        var session = Grammar.Engine.Start(card);
        if (WatchedEventPartition.Read(new Phrase(instruction, card), session, new TriggerDef.AttacksSelf("this creature"),
                instruction, word: null) is not { Node: var frame }
            || TriggerProduct.InstructionFor(frame) is not { } then
            || ((then.Needs(frame.Effect) | TriggerProduct.AmountNeeds(frame.Effect, frame.Targets)) & ~FromTheCost) != 0)
            return null;
        return new TriggeredAbilityDef(new TriggerDef.Reflexive(instruction), frame.Effect, frame.Targets)
        {
            Optional = frame.Optional,
        };
    }
}
