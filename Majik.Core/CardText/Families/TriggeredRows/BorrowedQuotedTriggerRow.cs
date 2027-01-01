using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>Borrow and untap one creature, then give the same object keywords and its own trigger (CR 608.2b–c, 611.2c).</summary>
internal sealed class BorrowedQuotedTriggerRow : TriggerInstructionRow
{
    private const string Prefix = "gain control of ";
    private const string TargetWords = "target creature an opponent controls";
    private const string Riders = " until end of turn. Untap it. Until end of turn, it gains trample, haste";
    private const string JoinQuote = ", and ";
    private static readonly Affected.Target Chosen = new(0);
    private static readonly EffectDef.GainControl Control = new(0) { Duration = DurationDef.UntilEndOfTurn };
    private static readonly EffectDef.Untap Untap = new(Chosen);
    private static readonly EffectDef.GrantKeywords Keywords = new(Chosen,
        Seq.Of(new AbilityDef.Keyword("Trample"), new AbilityDef.Keyword("Haste")), DurationDef.UntilEndOfTurn);
    private static readonly TargetSpec OpponentCreature = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls), 1, 1, TargetRules.None));

    internal override string Id => "borrowed-quoted-trigger";
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.SelfCreatureEntry;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && target == OpponentCreature;

    internal override bool Records(EffectDef effect) => effect is EffectDef.Instructions
        { Steps: [EffectDef.GainControl, EffectDef.Untap, EffectDef.GrantKeywords, EffectDef.GrantQuotedThisTurn] };

    internal override bool Matches(EffectDef effect) => QuoteOf(effect) is not null;

    // CR 608.2c: a joined reader can nest the keywords and the quote in a sequence.
    // The borrowing row owns this combination, including that alternate representation.
    internal static bool IsUnprovedVariant(EffectDef effect) =>
        effect is EffectDef.Instructions { Steps: [EffectDef.GainControl, ..] } instructions
        && HasQuote(instructions) && QuoteOf(instructions) is null;

    private static bool HasQuote(EffectDef effect) => effect is EffectDef.GrantQuotedThisTurn
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(HasQuote);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)
            || !QuotedAbility.TrySplit(phrase.Text, out var before, out var join, out var quote)
            || join != "and" || before != Prefix + TargetWords + Riders + ","
            || StaticGrantFamily.Granted(quote, QuotedAbility.Read(quote, default(Seq<CardSubtype>))) is not { } ability
            || !IsReward(ability)
            || RemovalPhrase.Read(phrase, TargetWords, session) != Chosen)
            return null;

        return new EffectDef.Instructions(Seq.Of<EffectDef>(Control, Untap, Keywords,
            new EffectDef.GrantQuotedThisTurn(ability, Chosen)))
        {
            Joins = Seq.Of(EffectDef.StepJoin.Sentence, EffectDef.StepJoin.Sentence, EffectDef.StepJoin.CommaAnd),
        };
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => QuoteOf(effect) is { } ability
        ? Prefix + renderer.Render(NodeKind.Filter, renderer.Target(Chosen.Slot)) + Riders
            + JoinQuote + "\"" + QuotedAbility.Render(ability, default) + "\""
        : null;

    private static TriggeredAbilityDef? QuoteOf(EffectDef effect) =>
        effect is EffectDef.Instructions
        {
            Steps: [var control, var untap, var keywords, EffectDef.GrantQuotedThisTurn { Who: var target, Ability: TriggeredAbilityDef ability }],
            Joins: [EffectDef.StepJoin.Sentence, EffectDef.StepJoin.Sentence, EffectDef.StepJoin.CommaAnd],
            Subjects.Count: 0,
        } && control == Control && untap == Untap && keywords == Keywords && target == Chosen && IsReward(ability) ? ability : null;

    private static bool IsReward(TriggeredAbilityDef ability) => ability is
    {
        When: TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer, PrintedReference: "this creature" },
        Targets.Count: 0, Word: null, If: null, Optional: false, EachModeOncePerTurn: false,
        RequiredAnchor: null, FunctionsIn: Zones.ZoneType.Battlefield,
        Effect: EffectDef.CreatePredefinedTokens
        {
            Count: QuantityDef.TriggeringCombatDamage, Token: var token, Tapped: true,
            Investigate: false, ExplicitYou: false, Creator: null,
        },
    } && token == PredefinedToken.Treasure;
}
