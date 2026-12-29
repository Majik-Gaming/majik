using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Connive : KeywordActionKind;
}

/// <summary>CR 701.50. Even a departed permanent connives, using its last controller.</summary>
internal sealed class ConniveKeywordCase : KeywordActionCase<KeywordActionKind.Connive>
{
    private const string Singular = " connives";
    private const string Plural = " connive";
    private static readonly int MaxAmount = KeywordActionFamilies.Get(KeywordActionFamilies.Connive).MaxAmount;
    internal override string Id => KeywordActionFamilies.Connive;
    internal override string Suffix => Plural;
    internal override string NumberedSuffix => Singular;
    internal override InstructionHost Hosts => InstructionHost.Trigger | InstructionHost.Activation;
    internal override bool TakesTarget(string description) => description is "target creature you control" or "target Hero you control";
    internal override bool DrawsForController(EffectDef.KeywordAction effect) =>
        effect.Subject is Affected.ThisObject or Affected.Target;
    internal override int CardsDrawn(EffectDef.KeywordAction effect) => effect.Amount?.Printed ?? 1;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        QuantityDef? amount = null;
        var last = text.LastIndexOf(' ');
        if (last < 0) return null;
        if (FixedNumber(text.AsSpan(last + 1)) is var count and > 0)
        {
            amount = QuantityDef.Of(count);
            text = text[..last];
        }

        var verb = text.EndsWith(Singular, StringComparison.Ordinal) ? Singular : Plural;
        if (!text.EndsWith(verb, StringComparison.Ordinal)) return null;
        var words = text[..^verb.Length];
        return (words == "they") == (verb == Plural) && ReadSubject(words, phrase, session) is { } subject
            ? new(new KeywordActionKind.Connive(), subject, amount) : null;
    }

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is
        { Subject: Affected.ThisObject or Affected.TriggeringPermanent or Affected.Target { Distributive: false, JoinedSource: null },
            Amount: null or QuantityDef.Fixed { Value: > 0 } } && (effect.Amount?.Printed ?? 1) <= MaxAmount;

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer)
    {
        var subject = SubjectWords(effect.Subject, renderer);
        return subject + (subject == "they" ? Plural : Singular)
            + (effect.Amount?.Printed is { } count ? FormattableString.Invariant($" {count}") : "");
    }

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        ICard source, Func<Permanent, bool>? givesUp) =>
        game.Self.Zones.Library.CardsView.Count >= (effect.Amount?.Printed ?? 1) ? 4 : 0;

    internal override int? TargetValue(EffectDef.KeywordAction effect, Game.GameContext game, object candidate) =>
        candidate is Permanent { Controller: { } controller, IsPresentOnBattlefield: true } permanent
        && controller == game.Self && controller.Zones.Library.CardsView.Count >= (effect.Amount?.Printed ?? 1)
            ? 4 + Players.Agents.BotPolicies.CreatureActionChoices.ArmyValue(permanent) : 0;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        effect.Subject!.NamedObject(context) is (Permanent permanent, { } subject)
            ? Fx.ConniveAsync(permanent, subject, effect.Amount?.Evaluate(context) ?? 1, context.Resolution)
            : ValueTask.CompletedTask;
}
