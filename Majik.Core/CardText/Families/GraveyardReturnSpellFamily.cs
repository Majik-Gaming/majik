using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Return target creature card from your graveyard to your hand.", "Return up to two target creature cards from your
/// graveyard to the battlefield." as a spell paragraph of a one-face instant or sorcery (CR 113.3a, 115.1a, 601.2c,
/// 608.2b), read by <see cref="SpellLineFamily"/>. The parameters are the destination ("hand", "battlefield",
/// "battlefield-tapped", "library", "library-bottom") and the target words without "from your graveyard", each comma written as " &amp;". The definition
/// is a <see cref="SpellDef"/> of one target slot and the <see cref="EffectDef.ReturnFromGraveyard"/> the effect reader gives.
/// </summary>
public sealed class GraveyardReturnSpellFamily : SpellLineFamily
{
    internal override bool ReadsFuseSpellPair => true;

    public const string FamilyName = "graveyard-return-spell";

    /// <summary>The partition of a return to the hand.</summary>
    public const string ToHand = "hand";

    /// <summary>The partition of a return to the battlefield, tapped or not.</summary>
    public const string ToBattlefield = "battlefield";

    /// <summary>The partition of cards placed in their owner's library (CR 401.4).</summary>
    public const string ToLibrary = "library";

    internal const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352461493";

    private const string Suspected = "battlefield-suspect";
    private const string Tapped = "battlefield-tapped";
    private const string From = " from your graveyard";

    public GraveyardReturnSpellFamily() : base(FamilyName, "CR 109.5", "CR 113.3a", "CR 115.1a", "CR 400.7",
        "CR 401.4", "CR 601.2c", "CR 603.6a", "CR 608.2b") => Info = Info with
    {
        Item = Item,
        Form = ProofForm.Scenarios,
        Partitions = [ToHand, ToBattlefield, ToLibrary],
    };

    /// <summary>The partition of a reading.</summary>
    public static string PartitionOf(LineReading reading) => Head(reading) switch
    {
        ToHand => ToHand,
        ToLibrary or Bottom => ToLibrary,
        _ => ToBattlefield,
    };

    private const string Bottom = "library-bottom";

    private protected override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Return ", StringComparison.Ordinal)
        && paragraph.Contains(From + " to ", StringComparison.Ordinal)
        || paragraph.StartsWith("Put ", StringComparison.Ordinal)
        && paragraph.Contains(From + " on ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef>(NodeKind.Effect, words with { ExactX = true });

    private protected override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 1, Effect: EffectDef.ReturnFromGraveyard };

    private protected override string PartitionOfFrame(SpellDef spell) =>
        ((EffectDef.ReturnFromGraveyard)spell.Effect).To switch
        {
            ReturnTo.Hand => ToHand,
            ReturnTo.LibraryTop or ReturnTo.LibraryBottom => ToLibrary,
            _ => ToBattlefield,
        };

    private protected override string Parameters(string partition, SpellDef spell, string words)
    {
        var effect = (EffectDef.ReturnFromGraveyard)spell.Effect;
        var to = effect.To;
        var target = GraveyardTargetPhrase.Print(spell.Targets[0])!;
        return (effect.SuspectReturned ? Suspected : to is ReturnTo.Battlefield { Tapped: true } ? Tapped : to is ReturnTo.LibraryBottom ? Bottom : partition)
            + ";" + target[..^From.Length].Replace(",", " &", StringComparison.Ordinal);
    }

    private protected override string? Instruction(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        if (parts is not ([ToHand or ToBattlefield or Tapped or Suspected or ToLibrary or Bottom, _])) return null;
        var destination = parts[0] switch
        {
            ToHand => " to your hand",
            ToLibrary => " on top of your library",
            Bottom => " on the bottom of your library",
            Suspected => " to the battlefield" + GraveyardReturnEffectFamily.SuspectIt,
            Tapped => " to the battlefield tapped",
            _ => " to the battlefield",
        };
        var verb = parts[0] is ToLibrary or Bottom ? "put" : "return";
        return $"{verb} {parts[1].Replace(" &", ",", StringComparison.Ordinal)}{From}{destination}";
    }
}
