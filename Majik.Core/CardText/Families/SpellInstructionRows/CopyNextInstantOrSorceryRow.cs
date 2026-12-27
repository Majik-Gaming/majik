using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 603.7, 707.10c. The same instruction can be printed on a spell or in an ability.</summary>
internal sealed class CopyNextInstantOrSorceryRow : SpellInstructionRow
{
    private const string Head = "when you next cast an instant or sorcery spell this turn, copy ";
    private const string Separate = ". You may choose new targets for the copy";
    private const string Joined = " and you may choose new targets for the copy";

    internal override string Id => "copy-next-instant-or-sorcery";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith(
        "When you next cast an instant or sorcery spell this turn, copy ", StringComparison.Ordinal);

    internal static string Print(bool it = false, bool joined = false) =>
        Head + (it ? "it" : "that spell") + (joined ? Joined : Separate);

    internal static EffectDef.CopyNextInstantOrSorcery? Read(string words) =>
        words.StartsWith(Head, StringComparison.Ordinal) && words.AsSpan(Head.Length) is
            "that spell" + Separate or "it" + Separate or "that spell" + Joined or "it" + Joined
            ? new() : null;

    internal static EffectDef.CopyNextInstantOrSorcery? ReadActivated(string words) =>
        Read(words) is { } effect
            ? effect with
            {
                UsesIt = words.AsSpan(Head.Length).StartsWith("it", StringComparison.Ordinal),
                Joined = words.EndsWith(Joined, StringComparison.Ordinal),
            }
            : null;

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => Read(words.Text);

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.CopyNextInstantOrSorcery };

    internal override string Render(SpellDef spell) => Print();

    internal override string Canonical(string words) => Read(words) is null ? words : Print();
}
