using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Earthbend : KeywordActionKind;
}

/// <summary>CR 701.66. The target is chosen with the host ability or spell. The land retains its types and abilities.</summary>
internal sealed class EarthbendKeywordCase : KeywordActionCase<KeywordActionKind.Earthbend>
{
    private const string Word = "earthbend ";
    private const string LandYouControl = "target land you control";
    internal override string Id => KeywordActionFamilies.Earthbend;
    internal override string Prefix => Word;
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override bool TakesTarget(string description) => description == LandYouControl;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        FixedNumber(phrase.Text.AsSpan(Word.Length)) is > 0 and var count
        && ReadSubject(LandYouControl, phrase, session) is Affected.Target target
            ? new(new KeywordActionKind.Earthbend(), target, QuantityDef.Of(count)) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is
    {
        Subject: Affected.Target { Distributive: false, JoinedSource: null },
        Amount: QuantityDef.Fixed { Value: > 0 },
    };

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        FormattableString.Invariant($"{Word}{effect.Amount!.Printed}");

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        ICard source, Func<Permanent, bool>? givesUp) => 2 * effect.Amount!.Printed!.Value;

    internal override int? TargetValue(EffectDef.KeywordAction effect, Game.GameContext game, object candidate) =>
        candidate is Permanent land ? (land.IsTapped ? 2 : 1) + land.Counters.Count(Counters.CounterType.PlusOnePlusOne) : null;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        if (effect.Subject!.NamedObject(context) is (Permanent land, { }))
            EarthbendAction.Apply(land, context.Controller, effect.Amount!.Evaluate(context), land.ActiveEffects,
                context.Resolution, context.SourceCard);
        return ValueTask.CompletedTask;
    }
}
