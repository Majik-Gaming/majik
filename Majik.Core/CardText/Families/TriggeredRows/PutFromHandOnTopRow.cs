using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Put two cards from your hand on top of your library in any order" (CR 401.4, 608.2c), after a trigger or as a
/// step after other instructions of a spell, a trigger or an activation.</summary>
internal sealed class PutFromHandOnTopRow : TriggerInstructionRow
{
    private const string Start = "put ";
    private const string Middle = " from your hand on top of your library";
    private const string AnyOrder = " in any order";

    internal override string Id => "put-from-hand-on-top";
    internal override InstructionHost JoinedHosts =>
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } =
        ["put a card from your hand ", "put two cards from your hand ", "put three cards from your hand "];

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutFromHandOnTop;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PutFromHandOnTop { Count: >= 1 and <= 3 };
    // It reads the hand as the steps before it left it, and nothing they chose (CR 608.2c).
    internal override bool Joins(EffectDef effect) => Matches(effect);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => Parse(phrase.Text);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => Parse(phrase.Text);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PutFromHandOnTop put && Matches(put) ? Print(put.Count) : null;

    private static string Print(int count) =>
        $"{Start}{CardCount.Words(count, extended: true)}{Middle}{(count > 1 ? AnyOrder : "")}";

    private static EffectDef.PutFromHandOnTop? Parse(string text)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.Contains(Middle, StringComparison.Ordinal))
            return null;
        for (var count = 1; count <= 3; count++)
            if (text == Print(count)) return new EffectDef.PutFromHandOnTop(count);
        return null;
    }
}
