using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Return target creature card from your graveyard to your hand.", "Return up to two target creature cards from your
/// graveyard to the battlefield." as the one paragraph instruction of a one-face instant or sorcery (CR 113.3a, 115.1a,
/// 601.2c, 608.2b). The parameters are the destination ("hand", "battlefield", "battlefield-tapped") and the target words
/// without "from your graveyard", each comma written as " &amp;". The definition is a <see cref="SpellDef"/> of one target
/// slot and the <see cref="EffectDef.ReturnFromGraveyard"/> the effect reader gives.
/// </summary>
public sealed class GraveyardReturnSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "graveyard-return-spell";

    /// <summary>The partition of a return to the hand.</summary>
    public const string ToHand = "hand";

    /// <summary>The partition of a return to the battlefield, tapped or not.</summary>
    public const string ToBattlefield = "battlefield";

    internal const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352461493";

    private const string Tapped = "battlefield-tapped";
    private const string From = " from your graveyard";

    public GraveyardReturnSpellFamily() : base(FamilyName, "CR 109.5", "CR 113.3a", "CR 115.1a", "CR 400.7",
        "CR 601.2c", "CR 603.6a", "CR 608.2b") => Info = Info with
    {
        Item = Item,
        Form = ProofForm.Scenarios,
        Partitions = [ToHand, ToBattlefield],
    };

    /// <summary>The partition of a reading.</summary>
    public static string PartitionOf(LineReading reading) =>
        reading.Parameters.StartsWith(ToHand + ";", StringComparison.Ordinal) ? ToHand : ToBattlefield;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || card.Faces.Count != 0 || !LineText.HasOneFace(card) || !LineText.IsInstantOrSorcery(card))
            return null;
        var bare = LineText.Bare(text);
        if (!bare.StartsWith("Return ", StringComparison.Ordinal) || !bare.EndsWith('.')
            || !bare.Contains(From + " to ", StringComparison.Ordinal) || Spell(bare[..^1]) is not { } spell) return null;
        var reading = new LineReading(Name, Parameters(spell));
        return PrintLine(reading) == bare ? reading : null;
    }

    private static SpellDef? Spell(string instruction)
    {
        var session = Grammar.Engine.Start();
        var effect = session.Read<EffectDef>(NodeKind.Effect, new Phrase(instruction));
        return effect is EffectDef.ReturnFromGraveyard && session.Targets.Count == 1
            ? new SpellDef(new Seq<TargetSpec>(session.Targets), effect)
            : null;
    }

    private static string Parameters(SpellDef spell)
    {
        var to = ((EffectDef.ReturnFromGraveyard)spell.Effect).To;
        var words = GraveyardTargetPhrase.Print(spell.Targets[0])!;
        return (to switch { ReturnTo.Hand => ToHand, ReturnTo.Battlefield { Tapped: true } => Tapped, _ => ToBattlefield })
            + ";" + words[..^From.Length].Replace(",", " &", StringComparison.Ordinal);
    }

    // The instruction a citation's parameters stand for: only the canonical spelling, the one the reader writes.
    private static (SpellDef Spell, string Instruction)? Of(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        if (parts is not ([ToHand or ToBattlefield or Tapped, _])) return null;
        var destination = parts[0] switch
        {
            ToHand => " to your hand",
            Tapped => " to the battlefield tapped",
            _ => " to the battlefield",
        };
        var instruction = $"return {parts[1].Replace(" &", ",", StringComparison.Ordinal)}{From}{destination}";
        return Spell(instruction) is { } spell && Parameters(spell) == reading.Parameters ? (spell, instruction) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && Of(reading) is var (_, instruction)
            ? SliceInfo.Sentence(instruction) + "."
            : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        PrintLine(reading) is null ? null : Of(reading)!.Value.Spell;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 1, Effect: EffectDef.ReturnFromGraveyard }) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (TargetSpecSource.TryWrite(spell.Targets[0], writer) is not { } target
            || Of(new LineReading(Name, Parameters(spell))) is not { } read || read.Spell != spell
            || spell.Effect.SourceIn(writer) is not { } effect) return null;
        writer.Namespaces.UnionWith(["Majik.Core.CardText.Families", "Majik.Core.Targeting", "Majik.Core.Zones"]);
        return AbilitySourceCall.Needing($"Spell(static targets => targets.Target({target}),\n            {effect})",
            [.. writer.Namespaces]);
    }
}
