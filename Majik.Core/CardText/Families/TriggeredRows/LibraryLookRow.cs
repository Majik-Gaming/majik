using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Scry N" and "surveil N" as the instruction of a triggered ability (CR 701.22, 701.25): the ability's controller
/// looks at their own library, a fixed number of cards. "You may" before it is the choice as the ability resolves (CR 603.5).
/// The grammar reads these words only as a step, which a lone one is another line family's, so the row reads them. The lines
/// about the source's own entry and death that are one action stay <see cref="KeywordActionLineFamily"/>'s, which defines
/// them with this frame.</summary>
internal sealed class LibraryLookRow : TriggerInstructionRow
{
    internal override string Id => "library-look";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["scry ", "surveil ", "you scry ", "you surveil "];
    internal override bool Records(EffectDef effect) => effect is EffectDef.LibraryLook;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.LibraryLook { Count: QuantityDef.Fixed { Value: > 0 } };
    internal override bool MayBeOptional(EffectDef effect) => true;

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session ? Read(phrase, session) : null;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("scry ", StringComparison.Ordinal) || phrase.Text.StartsWith("surveil ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("you scry ", StringComparison.Ordinal) || phrase.Text.StartsWith("you surveil ", StringComparison.Ordinal)
            ? session.Read<EffectDef.LibraryLook>(NodeKind.Effect, phrase with { AsStep = true })
            : null;
}
