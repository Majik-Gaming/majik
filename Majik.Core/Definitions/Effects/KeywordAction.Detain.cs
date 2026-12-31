using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Detain : KeywordActionKind;
}

/// <summary>CR 701.35a, 608.2b. Detain the still-legal targets or the permanents in the group as it resolves.</summary>
internal sealed class DetainKeywordCase : KeywordActionCase<KeywordActionKind.Detain>
{
    private const string Word = "detain ";
    internal override string Id => KeywordActionFamilies.Detain;
    internal override string Prefix => Word;
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Word;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text[Word.Length..];
        var who = words switch
        {
            "each nonland permanent your opponents control with mana value 4 or less" =>
                AffectedGroupFamily.ReadSweepGroup(words, phrase.Card),
            "target creature an opponent controls" or "target nonland permanent an opponent controls"
                or "up to two target creatures your opponents control" or "up to two target nonland permanents your opponents control" =>
                (Affected?)session.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = words }),
            _ => null,
        };
        return who is null ? null : new(new KeywordActionKind.Detain(), who);
    }

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Amount: null, Subject: Affected.Target
        { JoinedSource: null } or Affected.Each { Distributive: true, SourceReference: null } }
        && (effect.Subject is not Affected.Each each || AffectedGroupFamily.PrintSweepGroup(each) is not null);

    internal override bool TakesTarget(Affected.Target subject, TargetSpec target) =>
        (target.Max > 1) == subject.Distributive && subject.NoEach == subject.Distributive;

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        Word + (effect.Subject is Affected.Each group ? AffectedGroupFamily.PrintSweepGroup(group)
            : SubjectWords(effect.Subject, renderer));

    internal override int? TargetValue(EffectDef.KeywordAction effect, GameContext game, object candidate) =>
        candidate is Permanent permanent ? PermanentBanWorth.Detain(game.Self, permanent) : null;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        var group = effect.Subject!.Resolve(context).OfType<Permanent>().Where(p => p.IsPresentOnBattlefield).ToArray();
        var effects = context.Controller.Game?.Services.Effects;
        if (effects is null) return ValueTask.CompletedTask;
        using (effects.ChangeTogether())
        {
            foreach (var permanent in group)
            {
                effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, permanent, context.Controller));
                effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotBlock, permanent, context.Controller));
                effects.Register(RuleEffects.CantActivate(permanent, excludesManaAbilities: false).UntilNextTurnOf(context.Controller));
            }
        }
        context.Controller.Bus?.Publish(new KeywordActionEvent(KeywordActionFamilies.Detain, context.Controller, 1, group));
        return ValueTask.CompletedTask;
    }
}
