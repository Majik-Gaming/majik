using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Mill four cards. You may put a land card from among them into your hand" after a trigger (CR 608.2c, 701.17).
/// The pick is one instruction with the mill, which only it can name (CR 701.17c).</summary>
internal sealed class MillThenTakeRow : TriggerInstructionRow
{
    private const string Start = "mill ";
    private const string NewSentence = ". You may put ";
    private const string SameSentence = ", then you may put ";
    private const string Among = " card from among ";
    private const string End = " into your hand";

    internal override string Id => "mill-then-take";

    internal override bool Records(EffectDef effect) => effect is EffectDef.MillThenTake;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.MillThenTake take && Print(take) is not null;
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => Parse(phrase.Text);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.MillThenTake take ? Print(take) : null;

    private static string Words(EffectDef.MilledName name) => name switch
    {
        EffectDef.MilledName.Them => "them",
        EffectDef.MilledName.TheMilledCards => "the milled cards",
        EffectDef.MilledName.CardsMilledThisWay => "the cards milled this way",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    private static string? Print(EffectDef.MillThenTake take) =>
        take.Count > 0 && CardCount.Words(take.Count, extended: true) is { } cards
            ? $"{Start}{cards}{(take.SameSentence ? SameSentence : NewSentence)}{CardKindPhrase.Print(take.What)}"
                + $"{Among}{Words(take.Called)}{End}"
            : null;

    private static EffectDef.MillThenTake? Parse(string text)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal)) return null;
        var among = text.IndexOf(Among, StringComparison.Ordinal);
        if (among < 0) return null;
        var sameSentence = text.Contains(SameSentence, StringComparison.Ordinal);
        var join = sameSentence ? SameSentence : NewSentence;
        var at = text.IndexOf(join, StringComparison.Ordinal);
        if (at < 0 || at + join.Length >= among
            || CardCount.Read(text.AsSpan(Start.Length, at - Start.Length), extended: true) is not { } count
            || CardKindPhrase.Read(text[(at + join.Length)..among]) is not { } what)
            return null;
        foreach (var called in Enum.GetValues<EffectDef.MilledName>())
        {
            var take = new EffectDef.MillThenTake(count, what) { Called = called, SameSentence = sameSentence };
            if (Print(take) == text) return take;
        }

        return null;
    }
}
