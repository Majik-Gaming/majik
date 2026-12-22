using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.38, 701.20a, 701.24d, 608.2c. The council's dilemma spell that reveals a creature card for each vote
/// for its first choice and puts in a permanent card from hand for each vote for its second, read as the whole line of an
/// ordinary instant or sorcery. The ability word has no rules meaning (CR 207.2c). Every other vote line stays refused.</summary>
public sealed class VoteSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "vote-reveal-creatures-and-hand-entry";

    private const string Prefix = "Council's dilemma — Starting with you, each player votes for ";

    public VoteSpellFamily() : base(FamilyName, "CR 608.2c", "CR 701.20a", "CR 701.24d", "CR 701.38a", "CR 701.38b")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348769476" };
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card is not { Faces.Count: 0, Layout: null or "normal" }
            || !LineText.IsInstantOrSorcery(card) || !text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var words = text[Prefix.Length..].Split(' ', 4);
        if (words.Length != 4 || words[1] != "or" || !words[2].EndsWith('.')) return null;
        var (first, second) = (words[0], words[2][..^1]);
        return Known(first, second) && text == Printed(first, second)
            ? new LineReading(FamilyName, $"{first}/{second}") : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        ChoicesOf(reading) is var (first, second) ? Printed(first, second) : null;

    public override SpellDef? DefineSpell(LineReading reading) => ChoicesOf(reading) is var (first, second)
        ? new SpellDef(default, new EffectDef.Vote(Seq.Of(first, second), new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.RevealCreaturesToBattlefieldThenShuffle(new QuantityDef.VotesFor(first)),
            new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard())
                { MaximumCount = new QuantityDef.VotesFor(second) }))))
        : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.Vote { Options.Count: 2 } vote }
            || DefineSpell(new LineReading(FamilyName, $"{vote.Options[0]}/{vote.Options[1]}"))?.Effect is not { } wanted
            || !wanted.Equals(vote)) return null;

        var writer = new DefinitionSourceWriter(cardName);
        return spell.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }

    private static (string First, string Second)? ChoicesOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
        && reading.Parameters.Split('/') is [var first, var second] && Known(first, second)
            ? (first, second) : null;

    /// <summary>Two different words, each as the card prints it in its own outcome.</summary>
    private static bool Known(string first, string second) =>
        first != second && IsWord(first) && IsWord(second);

    private static bool IsWord(string word) => word.Length > 0 && word.All(char.IsAsciiLetterLower);

    private static string Printed(string first, string second) =>
        $"{Prefix}{first} or {second}. "
        + $"Reveal cards from the top of your library until you reveal a creature card for each {first} vote. "
        + "Put those creature cards onto the battlefield, then shuffle the rest into your library. "
        + $"You may put a permanent card from your hand onto the battlefield for each {second} vote.";
}
