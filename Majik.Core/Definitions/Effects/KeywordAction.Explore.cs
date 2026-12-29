using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Explore : KeywordActionKind;
}

/// <summary>CR 701.44. The named permanent explores, with its last controller if it left.</summary>
internal sealed class ExploreKeywordCase : KeywordActionCase<KeywordActionKind.Explore>
{
    private const string Verb = " explores";
    internal override string Id => KeywordActionFamilies.Explore;
    internal override string Suffix => Verb;
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override bool TakesTarget(string description) => description == "target creature you control";

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.EndsWith(Verb, StringComparison.Ordinal)
        && ReadSubject(phrase.Text[..^Verb.Length], phrase, session) is { } subject
        ? new(new KeywordActionKind.Explore(), subject) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is
        { Subject: Affected.ThisObject or Affected.TriggeringPermanent or Affected.Target { Distributive: false, JoinedSource: null },
            Amount: null };

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => SubjectWords(effect.Subject, renderer) + Verb;
    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) => 3;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        effect.Subject!.NamedObject(context) is ({ } card, { } subject)
            ? ExploreAction.ExploreAsync(card, subject, context.Resolution) : ValueTask.CompletedTask;
}
