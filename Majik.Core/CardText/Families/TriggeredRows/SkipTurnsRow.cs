using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The controller skips a printed number of turns. The instruction can follow an unrelated effect (CR 608.2c, 614.10a).</summary>
internal sealed class SkipTurnsRow : TriggerInstructionRow
{
    private const string Start = "you skip your next ";
    private const string Singular = Start + "turn";
    private const string Plural = " turns";

    internal override string Id => "skip-turns";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.SkipTurns),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation, [Start]);
    internal override InstructionHost JoinedHosts => Exposure.Hosts;
    internal override IReadOnlyList<string> JoinedWords => [Start];
    internal override bool UsesOnlyController => true;
    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override bool Records(EffectDef effect) => effect is EffectDef.SkipTurns;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.SkipTurns { Count: var count }
        && (count == 1 || LineText.NumberWord(count) is not null);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadWords(phrase);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => ReadWords(phrase);

    private static EffectDef? ReadWords(Phrase phrase)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (text == Singular) return new EffectDef.SkipTurns(1);
        return text.StartsWith(Start, StringComparison.Ordinal) && text.EndsWith(Plural, StringComparison.Ordinal)
            && text.Length > Start.Length + Plural.Length && LineText.NumberOf(text[Start.Length..^Plural.Length]) is > 1 and var count
            ? new EffectDef.SkipTurns(count) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => effect switch
    {
        EffectDef.SkipTurns { Count: 1 } => Singular,
        EffectDef.SkipTurns { Count: var count } when Matches(effect) => Start + LineText.NumberWord(count) + Plural,
        _ => null,
    };
}
