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

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Goad(GoadBlockTiming Block = GoadBlockTiming.None,
        GoadCount Count = GoadCount.None, Affected.ThisObject? CounterRecipient = null) : KeywordActionKind;
}

internal enum GoadBlockTiming { None, BlockThenGoad, UntilYourNextTurn, Unblockable, GoadThenBlock }
internal enum GoadCount { None, Creatures, Power }

/// <summary>CR 701.15, 608.2b. Goad the selected creatures for the controller of this resolution.</summary>
internal sealed class GoadKeywordCase : KeywordActionCase<KeywordActionKind.Goad>
{
    internal const string Word = "goad ";
    private const string BlockClause = " can't block this turn. Goad ";
    private const string GroupBlock = ". Until your next turn, those creatures can't block";
    private const string UntilNextTurn = "Until your next turn, ";
    private const string Unblockable = " can't be blocked. Goad that creature";
    private const string PerOpponent = "for each opponent, goad ";
    private const string EachCreature = "up to one target creature";
    private const string PerOpponentWords = PerOpponent + EachCreature;
    private const string PerOpponentPower = " that opponent controls. Put X +1/+1 counters on ";
    private const string TotalPower = ", where X is the total power of creatures goaded this way";
    private const string PerOpponentBlock = " that player controls. Those creatures can't block this turn";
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
    internal override IReadOnlyList<string> OtherReadEnds => [Unblockable, TotalPower, PerOpponentBlock];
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
        if (text.StartsWith(PerOpponentWords, StringComparison.OrdinalIgnoreCase))
        {
            var tail = text[PerOpponentWords.Length..];
            var power = tail.StartsWith(PerOpponentPower, StringComparison.Ordinal)
                && tail.EndsWith(TotalPower, StringComparison.Ordinal)
                && SelfReference.IsWholeReference(tail[PerOpponentPower.Length..^TotalPower.Length], phrase.Card);
            if (!power && tail != PerOpponentBlock) return null;
            var spec = session.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = EachCreature })!;
            var source = power ? new Affected.ThisObject(tail[PerOpponentPower.Length..^TotalPower.Length]) : null;
            var action = power ? new KeywordActionKind.Goad(Count: GoadCount.Power, CounterRecipient: source)
                : new KeywordActionKind.Goad(GoadBlockTiming.GoadThenBlock);
            return new(action, new Affected.Target(session.DeclareTarget(spec.ForEachOpponent()), Distributive: true));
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
                ? new(new KeywordActionKind.Goad(Count: GoadCount.Creatures, CounterRecipient: new(source)), EnchantedOpponents)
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

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Amount: null } && effect switch
    {
        { Action: KeywordActionKind.Goad { Count: GoadCount.Creatures, CounterRecipient: not null, Block: GoadBlockTiming.None, Count: GoadCount.None, CounterRecipient: null },
            Subject: Affected.Each group } => group == EnchantedOpponents,
        { Action: KeywordActionKind.Goad { Count: GoadCount.Power, CounterRecipient: not null, Block: GoadBlockTiming.None }
            or KeywordActionKind.Goad { Block: GoadBlockTiming.GoadThenBlock, Count: GoadCount.None, CounterRecipient: null },
            Subject: Affected.Target { JoinedSource: null, Distributive: true, NoEach: false } } => true,
        { Action: KeywordActionKind.Goad { Block: GoadBlockTiming.Unblockable, Count: GoadCount.None, CounterRecipient: null },
            Subject: Affected.Target { JoinedSource: null, Distributive: false, NoEach: false } } => true,
        { Action: KeywordActionKind.Goad { Block: GoadBlockTiming.UntilYourNextTurn, Count: GoadCount.None, CounterRecipient: null }, Subject: Affected.Each group }
            => AffectedGroupFamily.PrintSweepGroup(group) == "all creatures your opponents control",
        { Action: KeywordActionKind.Goad { Block: GoadBlockTiming.BlockThenGoad, Count: GoadCount.None, CounterRecipient: null }, Subject: Affected.Target target }
            => target.JoinedSource is null && target.Distributive == target.NoEach,
        { Action: KeywordActionKind.Goad { Block: GoadBlockTiming.None },
            Subject: Affected.ThisObject or Affected.Target { JoinedSource: null, Distributive: false, NoEach: false } } => true,
        _ => false,
    };

    internal override bool TakesTarget(string description) =>
        description is "target creature" or "target creature an opponent controls" or "target creature defending player controls";

    internal override bool TakesTarget(Affected.Target subject, TargetSpec target) => subject.Distributive
        ? target is { Min: 0, Max: 3, EachOpponent: false, Description: "up to three target creatures" }
            || target is { Min: 0, Max: 1, EachOpponent: true, Description: EachCreature }
        : base.TakesTarget(subject, target);

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        (KeywordActionKind.Goad)effect.Action switch
        {
            { Count: GoadCount.Creatures, CounterRecipient: { } source } =>
                Word + Enchanted + PutOn + SubjectWords(source, renderer) + ForEachGoaded,
            { Count: GoadCount.Power, CounterRecipient: { } source } =>
                PerOpponentWords + PerOpponentPower + SubjectWords(source, renderer) + TotalPower,
            { Block: GoadBlockTiming.GoadThenBlock } => PerOpponentWords + PerOpponentBlock,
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
            KeywordActionKind.Goad { Count: not GoadCount.None and var count, CounterRecipient: { } source } =>
                $"new KeywordActionKind.Goad(Count: GoadCount.{count}, CounterRecipient: {source.SourceIn(writer)})",
            KeywordActionKind.Goad { Block: not GoadBlockTiming.None and var block } =>
                $"new KeywordActionKind.Goad(GoadBlockTiming.{block})",
            _ => base.Source(action, writer),
        };

    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) =>
        effect.Action is KeywordActionKind.Goad { CounterRecipient: not null }
            ? base.Needs(effect) | TriggerOffer.SourcePermanent : base.Needs(effect);

    internal override int? TargetValue(EffectDef.KeywordAction effect, GameContext game, object candidate) =>
        candidate is Permanent creature ? CombatDesignationWorth.Goad(game, creature) : null;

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
        if (action.Block == GoadBlockTiming.GoadThenBlock) Ban(DurationDef.UntilEndOfTurn, CannotBlock);

        var count = action.Count switch
        {
            GoadCount.Creatures => goaded.Count,
            GoadCount.Power => Math.Max(0, goaded.Sum(creature => creature.GetEffectivePower())),
            _ => 0,
        };
        return count > 0 && action.CounterRecipient is { } source
            ? new EffectDef.PutCounters(source, CounterType.PlusOnePlusOne, count).Resolve(context)
            : ValueTask.CompletedTask;

        void Ban(DurationDef duration, Seq<RuleChange> changes) => new EffectDef.PermanentBan(effect.Subject, changes, duration)
            .Apply(recipients.OfType<Permanent>(), context.Controller);
    }
}
