using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Goad(GoadBlockTiming Block = GoadBlockTiming.None,
        Affected.ThisObject? CounterRecipient = null) : KeywordActionKind;
    internal sealed record InvestigateAndClearGoad : KeywordActionKind;
}

internal enum GoadBlockTiming { None, BlockThenGoad, UntilYourNextTurn, Unblockable }

/// <summary>CR 701.15, 608.2b. Goad the selected creatures for the controller of this resolution.</summary>
internal sealed class GoadKeywordCase : KeywordActionCase<KeywordActionKind.Goad>
{
    internal const string Word = "goad ";
    private const string BlockClause = " can't block this turn. Goad ";
    private const string GroupBlock = ". Until your next turn, those creatures can't block";
    private const string UntilNextTurn = "Until your next turn, ";
    private const string Unblockable = " can't be blocked. Goad that creature";
    private const string Enchanted = "each creature your opponents control that's enchanted by an Aura you control";
    private const string PutOn = ". Put a +1/+1 counter on ";
    private const string ForEachGoaded = " for each creature goaded this way";
    private static readonly Affected.Each EnchantedOpponents = new(Selector.Permanents(
        ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls
        & ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura) & ObjectFilter.YouControl)));
    private static readonly Seq<RuleChange> CannotBeBlocked = Seq.Of<RuleChange>(new RuleChange.CantBeBlocked());
    private static readonly Seq<RuleChange> CannotBlock = Seq.Of<RuleChange>(new RuleChange.CantBlock());
    internal override string Id => "goad";
    internal override string Prefix => Word;
    internal override string? JoinedSuffix => "Goad that creature";
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Word;
    internal override string Suffix => "Goad them";
    internal override string CountedSuffix => "Goad it";
    internal override IReadOnlyList<string> OtherReadEnds { get; } = [Unblockable];
    internal override string OptionalQuestion => "goad the creature";

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (text.StartsWith(UntilNextTurn, StringComparison.OrdinalIgnoreCase)
            && text.EndsWith(Unblockable, StringComparison.Ordinal))
        {
            var target = TargetWords(text[UntilNextTurn.Length..^Unblockable.Length], phrase, session);
            return target is not null ? new(new KeywordActionKind.Goad(GoadBlockTiming.Unblockable), target) : null;
        }
        if (text.IndexOf(BlockClause, StringComparison.Ordinal) is > 0 and var split)
        {
            var targeted = session.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = text[..split] });
            return targeted is not null && text[(split + BlockClause.Length)..] == (targeted.Distributive ? "them" : "it")
                ? new(new KeywordActionKind.Goad(GoadBlockTiming.BlockThenGoad), targeted) : null;
        }
        if (!text.StartsWith(Word, StringComparison.OrdinalIgnoreCase)) return null;
        if (text.EndsWith(GroupBlock, StringComparison.Ordinal)
            && AffectedGroupFamily.ReadSweepGroup(text[Word.Length..^GroupBlock.Length], phrase.Card) is { } group
            && AffectedGroupFamily.PrintSweepGroup(group) == "all creatures your opponents control")
            return new(new KeywordActionKind.Goad(GoadBlockTiming.UntilYourNextTurn), group);
        var words = text[Word.Length..];
        if (words.StartsWith(Enchanted + PutOn, StringComparison.Ordinal) && words.EndsWith(ForEachGoaded, StringComparison.Ordinal))
        {
            var source = words[(Enchanted.Length + PutOn.Length)..^ForEachGoaded.Length];
            return SelfReference.IsWholeReference(source, phrase.Card)
                ? new(new KeywordActionKind.Goad(CounterRecipient: new(source)), EnchantedOpponents)
                : null;
        }
        return TargetWords(words, phrase, session) is { } chosen ? For(chosen) : null;
    }

    private Affected.Target? TargetWords(string words, Phrase phrase, Grammar.Session session)
    {
        if (!TakesTarget(words)) return null;
        if (words == "target creature defending player controls")
            return new Affected.Target(session.DeclareTarget(TargetSpec.CreatureDefendingPlayerControls));
        return ReadSubject(words, phrase, session) as Affected.Target;
    }

    internal static EffectDef.KeywordAction For(Affected subject) => new(new KeywordActionKind.Goad(), subject);

    internal override bool Matches(EffectDef.KeywordAction effect) => effect.Amount is null && (effect.Action, effect.Subject) switch
    {
        (KeywordActionKind.Goad { CounterRecipient: not null, Block: GoadBlockTiming.None },
            Affected.Each group) => group == EnchantedOpponents,
        (KeywordActionKind.Goad { Block: GoadBlockTiming.Unblockable, CounterRecipient: null },
            Affected.Target { JoinedSource: null, Distributive: false, NoEach: false }) => true,
        (KeywordActionKind.Goad { Block: GoadBlockTiming.UntilYourNextTurn, CounterRecipient: null }, Affected.Each group)
            => AffectedGroupFamily.PrintSweepGroup(group) == "all creatures your opponents control",
        (KeywordActionKind.Goad { Block: GoadBlockTiming.BlockThenGoad, CounterRecipient: null }, Affected.Target target)
            => target.JoinedSource is null && target.Distributive == target.NoEach,
        (KeywordActionKind.Goad { Block: GoadBlockTiming.None, CounterRecipient: null },
            Affected.ThisObject or Affected.Target { JoinedSource: null, Distributive: false, NoEach: false }) => true,
        _ => false,
    };

    internal override bool TakesTarget(string description) =>
        description is "target creature" or "target creature an opponent controls" or "target creature defending player controls";

    internal override bool TakesTarget(Affected.Target subject, TargetSpec target) => subject.Distributive
        ? target is { Min: 0, Max: 3, EachOpponent: false, Description: "up to three target creatures" }
        : base.TakesTarget(subject, target);

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        (KeywordActionKind.Goad)effect.Action switch
        {
            { CounterRecipient: { } source } =>
                Word + Enchanted + PutOn + SubjectWords(source, renderer) + ForEachGoaded,
            { Block: GoadBlockTiming.Unblockable } => UntilNextTurn + SubjectWords(effect.Subject, renderer) + Unblockable,
            { Block: GoadBlockTiming.UntilYourNextTurn } => Word + AffectedGroupFamily.PrintSweepGroup((Affected.Each)effect.Subject!) + GroupBlock,
            { Block: GoadBlockTiming.BlockThenGoad } => SubjectWords(effect.Subject, renderer) + BlockClause
                + (effect.Subject is Affected.Target { Distributive: true } ? "them" : "it"),
            _ when effect.Subject is Affected.Target target && renderer.Target(target.Slot) == TargetSpec.CreatureDefendingPlayerControls
                => Word + TargetSpec.CreatureDefendingPlayerControls.Description,
            _ => Word + SubjectWords(effect.Subject, renderer),
        };

    internal override string Source(KeywordActionKind action, DefinitionSourceWriter writer) =>
        action switch
        {
            KeywordActionKind.Goad { CounterRecipient: { } source } =>
                $"new KeywordActionKind.Goad(CounterRecipient: {source.SourceIn(writer)})",
            KeywordActionKind.Goad { Block: not GoadBlockTiming.None and var block } =>
                $"new KeywordActionKind.Goad(GoadBlockTiming.{block})",
            _ => base.Source(action, writer),
        };

    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) =>
        effect.Action is KeywordActionKind.Goad { CounterRecipient: not null }
            ? base.Needs(effect) | TriggerOffer.SourcePermanent : base.Needs(effect);

    internal override int? TargetValue(EffectDef.KeywordAction effect, GameContext game, object candidate) =>
        candidate is Permanent creature ? CombatDesignationWorth.Goad(game, creature) : null;

    // CR 701.15d: the group needs a creature the caster hasn't goaded. A spell with targets needs one worth goading.
    internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell(EffectDef.KeywordAction effect) => probe =>
        probe.Ctx.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Any(creature => effect.Subject is Affected.Each group
                ? group.Includes(creature, probe.Caster) && probe.Caster.Game?.IsGoadedBy(probe.Caster, creature) != true
                : creature.IsEffectivelyCreature() && CombatDesignationWorth.Goad(probe.Ctx, creature) > 0);

    internal override int ActivationValue(EffectDef.KeywordAction effect, GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
        game.Opponents.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(creature => creature.IsEffectivelyCreature() && givesUp?.Invoke(creature) != true)
            .Select(creature => CombatDesignationWorth.Goad(game, creature)).DefaultIfEmpty().Max();

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        var recipients = effect.Subject!.Resolve(context);
        var action = (KeywordActionKind.Goad)effect.Action;
        if (action.Block == GoadBlockTiming.BlockThenGoad) Ban(DurationDef.UntilEndOfTurn, CannotBlock);
        if (action.Block == GoadBlockTiming.Unblockable) Ban(DurationDef.UntilYourNextTurn, CannotBeBlocked);
        var goaded = new GoadEffect(DurationDef.UntilYourNextTurn).Apply(context.Resolution, recipients);
        if (action.Block == GoadBlockTiming.UntilYourNextTurn) Ban(DurationDef.UntilYourNextTurn, CannotBlock);

        return goaded.Count > 0 && action.CounterRecipient is { } source
            ? new EffectDef.PutCounters(source, CounterType.PlusOnePlusOne, goaded.Count).Resolve(context)
            : ValueTask.CompletedTask;

        void Ban(DurationDef duration, Seq<RuleChange> changes) => new EffectDef.PermanentBan(effect.Subject, changes, duration)
            .Apply(recipients.OfType<Permanent>(), context.Controller);
    }
}

/// <summary>CR 608.2c, 701.15c. Count creatures before investigating, then clear resolved goads.</summary>
internal sealed class InvestigateAndClearGoadCase : KeywordActionCase<KeywordActionKind.InvestigateAndClearGoad>
{
    internal const string Printed = "investigate for each goaded creature you control. Then each creature you control is no longer goaded";
    private static readonly Affected.Each Group = new(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
    internal override string Id => "investigate-and-clear-goad";
    internal override string Prefix => "investigate for each goaded ";
    internal override InstructionHost Hosts => InstructionHost.Trigger;
    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text == Printed ? new(new KeywordActionKind.InvestigateAndClearGoad(), Group) : null;
    internal override bool Matches(EffectDef.KeywordAction effect) => effect.Amount is null && effect.Subject == Group;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Printed;

    internal override async ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        var count = Group.Resolve(context).OfType<Permanent>().Count(creature => Majik.Core.Game.Game.GoadersOf(creature) != 0);
        if (count != 0)
            await new EffectDef.CreatePredefinedTokens(QuantityDef.Of(count), PredefinedToken.Clue, Investigate: true)
                .Resolve(context).ConfigureAwait(false);
        GoadEffect.RemoveResolved(context.Resolution, Group.Resolve(context));
    }
}
