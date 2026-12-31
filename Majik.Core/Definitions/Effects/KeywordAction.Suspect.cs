using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Suspect : KeywordActionKind;
    internal sealed record ClearSuspect : KeywordActionKind;
    internal sealed record SuspectOrCounter : KeywordActionKind;
}

/// <summary>CR 701.60. Suspect the creature the instruction names at resolution.</summary>
internal sealed class SuspectKeywordCase : KeywordActionCase<KeywordActionKind.Suspect>
{
    internal const string Word = "suspect ";
    internal override string Id => "suspect";
    internal override string Prefix => Word;
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Word;
    internal override string OptionalQuestion => "suspect the creature";

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text[Word.Length..];
        var subject = words == "enchanted creature"
            ? new Affected.AttachedHost(Attachment.Enchanted)
            : TakesTarget(words) ? session.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = words })
            : ReadSubject(words, phrase, session);
        return subject is null ? null : new(new KeywordActionKind.Suspect(), subject);
    }

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is
        { Amount: null, Subject: Affected.ThisObject or Affected.TriggeringPermanent
            or Affected.AttachedHost { Attachment: Attachment.Enchanted, AnyPermanent: false }
            or Affected.Target { Distributive: false, JoinedSource: null, NoEach: false } };

    internal override bool TakesTarget(string description) => description is "target creature"
        or "target creature an opponent controls" or "up to one target creature"
        or "up to one target creature you control" or "up to one other target creature you control"
        or "up to one target creature an opponent controls";

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Word
        + (effect.Subject is Affected.AttachedHost ? "enchanted creature" : SubjectWords(effect.Subject, renderer));

    internal override int? TargetValue(EffectDef.KeywordAction effect, GameContext game, object candidate) =>
        candidate is Permanent permanent ? CombatDesignationWorth.Suspect(game, permanent) : null;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        foreach (var item in effect.Subject!.Resolve(context))
            if (item is Permanent permanent) SuspectAction.Apply(permanent, permanent.Ref);
        return ValueTask.CompletedTask;
    }
}

/// <summary>CR 701.60a. Remove the designation and the abilities it granted.</summary>
internal sealed class ClearSuspectKeywordCase : KeywordActionCase<KeywordActionKind.ClearSuspect>
{
    private const string Words = "all suspected creatures are no longer suspected";
    private static readonly Affected.Each Group = new(Selector.Permanents(ObjectFilter.Suspected & ObjectFilter.Is(CardType.Creature)));

    internal override string Id => "clear-suspect";
    internal override string Prefix => "all suspected ";
    internal override InstructionHost Hosts => InstructionHost.Trigger;
    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text == Words ? new(new KeywordActionKind.ClearSuspect(), Group) : null;
    internal override bool Matches(EffectDef.KeywordAction effect) => effect.Amount is null && effect.Subject == Group;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Words;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        if (context.Controller.Game is { } game)
            SuspectAction.Clear(effect.Subject!.Resolve(context), game.Services.Effects);
        return ValueTask.CompletedTask;
    }
}

/// <summary>CR 608.2c, 701.60. Choose the branch as the ability resolves.</summary>
internal sealed class SuspectOrCounterKeywordCase : KeywordActionCase<KeywordActionKind.SuspectOrCounter>
{
    private const string Start = "if this creature is suspected, ";
    private const string Otherwise = ". Otherwise, suspect it";
    private static readonly Affected.ThisObject Self = new("this creature");

    internal override string Id => "suspect-or-counter";
    internal override string Prefix => Start;
    internal override InstructionHost Hosts => InstructionHost.Activation;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.EndsWith(Otherwise, StringComparison.Ordinal)
        && session.Read<EffectDef.PutCounters>(NodeKind.Effect,
            phrase with { Text = phrase.Text[Start.Length..^Otherwise.Length], Referent = Referent.Source }) is
            { Who: Affected.ThisObject { PrintedReference: "it" }, Count: > 0 } counters
            && counters.Counter == CounterType.PlusOnePlusOne
            ? new(new KeywordActionKind.SuspectOrCounter(), Self, QuantityDef.Of(counters.Count)) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect.Subject == Self
        && effect.Amount is QuantityDef.Fixed { Value: > 0 };
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Start
        + renderer.Render(NodeKind.Effect, new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.PlusOnePlusOne, effect.Amount!.Printed!.Value))
        + Otherwise;
    internal override int ActivationValue(EffectDef.KeywordAction effect, GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
        source is Permanent permanent && givesUp?.Invoke(permanent) != true ? 3 : 0;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        if (Self.Resolve(context) is not [Permanent permanent]) return ValueTask.CompletedTask;
        if (permanent.IsSuspected)
            return new EffectDef.PutCounters(Self, CounterType.PlusOnePlusOne, effect.Amount!.Printed!.Value).Resolve(context);
        SuspectAction.Apply(permanent, permanent.Ref);
        return ValueTask.CompletedTask;
    }
}
