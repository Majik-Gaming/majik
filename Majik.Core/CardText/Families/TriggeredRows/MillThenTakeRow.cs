using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One instruction for a mill whose public cards the next choice names (CR 701.17c).</summary>
internal sealed class MillThenTakeRow : TriggerInstructionRow
{
    private const string Start = "mill ";
    private const string Among = " from among ";
    private const string Into = " into your hand";
    private const string To = " to your hand";
    private const string NewSentence = ". You may put ";
    private const string RequiredSentence = ". Put ";
    private const string SameSentence = ", then you may put ";
    private const string ReturnSentence = ", then you may return ";
    private static readonly string[] JoinsInPrint = [NewSentence, SameSentence, ReturnSentence, RequiredSentence];

    internal static bool NamesOwnMill(ReadOnlySpan<char> words) =>
        words.StartsWith(Start, StringComparison.OrdinalIgnoreCase)
        && words.Contains(" from among the cards milled this way into your hand", StringComparison.Ordinal);

    internal override string Id => "mill-then-take";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.MillThenTake),
        InstructionHost.Trigger | InstructionHost.Spell | InstructionHost.Activation, [Start], RequiredText: Among);
    internal override bool Records(EffectDef effect) => effect is EffectDef.MillThenTake;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.MillThenTake take
        && MillEffectFamily.CountWords(take.Count) is not null
        && (!take.Required || !take.SameSentence && !take.SaysReturn)
        && (!take.SaysReturn || take.SameSentence)
        && (take.When != EffectDef.HandSelectionCondition.IfDeclined || !take.Required)
        && (take.When != EffectDef.HandSelectionCondition.IfImpossible || take.Required)
        && HandSelectionWords.SupportsTail(take.Then, take.When);
    internal override bool Joins(EffectDef effect) => false;

    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.MillThenTake { Then: EffectDef.PutCounters }
        ? TriggerOffer.SourcePermanent : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var line = phrase.Text.AsSpan();
        if (!line.StartsWith(Start, StringComparison.OrdinalIgnoreCase)) return null;
        var among = line.IndexOf(Among, StringComparison.Ordinal);
        if (among < 0) return null;

        foreach (var join in JoinsInPrint)
        {
            var at = line[..among].IndexOf(join, StringComparison.Ordinal);
            if (at <= Start.Length || at + join.Length >= among
                || CardCount.Read(line[Start.Length..at], extended: true) is not { } count
                || HandSelectionWords.ReadNoun(phrase.Text[(at + join.Length)..among]) is not { } noun)
                continue;

            var saysReturn = join == ReturnSentence;
            var destination = saysReturn ? To : Into;
            var after = phrase.Text[(among + Among.Length)..];
            var end = after.IndexOf(destination, StringComparison.Ordinal);
            if (end < 0 || ReadName(after[..end]) is not { } called
                || !HandSelectionWords.ReadTail(after[(end + destination.Length)..], phrase, session, out var then, out var when))
                return null;
            var take = new EffectDef.MillThenTake(count, noun.Kind)
            {
                Called = called, NounStyle = noun.Style, SameSentence = join is SameSentence or ReturnSentence,
                Required = join == RequiredSentence, SaysReturn = saysReturn, Then = then, When = when,
            };
            return Matches(take) ? take : null;
        }

        return null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.MillThenTake take && Matches(take)
            ? Start + MillEffectFamily.CountWords(take.Count) + Join(take)
                + HandSelectionWords.PrintNoun(take.What, take.NounStyle) + Among + Words(take.Called)
                + (take.SaysReturn ? To : Into) + HandSelectionWords.PrintTail(take.Then, take.When, renderer)
            : null;

    private static string Join(EffectDef.MillThenTake take) =>
        take.Required ? RequiredSentence : take.SaysReturn ? ReturnSentence : take.SameSentence ? SameSentence : NewSentence;

    private static EffectDef.MilledName? ReadName(string name) => name switch
    {
        "them" => EffectDef.MilledName.Them,
        "the milled cards" => EffectDef.MilledName.TheMilledCards,
        "the cards milled this way" => EffectDef.MilledName.CardsMilledThisWay,
        "those cards" => EffectDef.MilledName.ThoseCards,
        _ => null,
    };

    private static string Words(EffectDef.MilledName name) => name switch
    {
        EffectDef.MilledName.Them => "them",
        EffectDef.MilledName.TheMilledCards => "the milled cards",
        EffectDef.MilledName.CardsMilledThisWay => "the cards milled this way",
        EffectDef.MilledName.ThoseCards => "those cards",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}
