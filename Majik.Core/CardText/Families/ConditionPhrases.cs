using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>What the condition families about a permanent share.</summary>
internal static class ConditionPhrases
{
    public const string Item = "Majik-Gaming/majik#6269";

    /// <summary>The conditions the attack restrictions added.</summary>
    public const string AttackItem = "Majik-Gaming/majik#6279";

    /// <summary>The condition printed after "unless", "if" or "as long as", or null when no family reads it and renders it
    /// back to the same words.</summary>
    /// <param name="onAttack">A condition about an attack is allowed.</param>
    /// <param name="withEventObject">A condition about a trigger's event object is allowed.</param>
    /// <param name="intervening">Conditions tied to the trigger's firing are allowed.</param>
    /// <param name="asStep">A condition on an instruction reached during resolution.</param>
    /// <param name="asStaticBonus">A condition in a static bonus or cost clause.</param>
    /// <param name="asActivationRestriction">A condition after "Activate only if".</param>
    internal static ConditionDef? Condition(string words, CardEntity? card, bool onAttack = false,
        bool withEventObject = false, bool intervening = false, bool asStep = false, bool asStaticBonus = false,
        bool asActivationRestriction = false)
    {
        if (words.Length == 0 || !char.IsLower(words[0]) && !words.Contains(" entered ", StringComparison.Ordinal)
            && !words.Contains(" didn't enter ", StringComparison.Ordinal)
            && !(intervening && (DamageToDepartingPermanentFamily.HasReceivedDamageWording(words)
                || DamageToDepartingPermanentFamily.DealerOf(words, card) is not null))) return null;
        var sentence = char.ToUpperInvariant(words[0]) + words[1..];
        var session = Grammar.Engine.Start(card);
        return session.Read<ConditionDef>(NodeKind.Condition, new Phrase(sentence, card) { AsStep = asStep }) is { } condition
            && (intervening || !NeedsIntervening(condition, asActivationRestriction))
            && (intervening || asStep || !AsksAtAMoment(condition))
            && (asStaticBonus || !NeedsStaticBonus(condition))
            && (onAttack || !condition.AsksTheAttack)
            && (withEventObject || !condition.AsksTheEventObject)
            && session.Render(NodeKind.Condition, condition) == sentence
            ? condition
            : null;
    }

    private static bool NeedsIntervening(ConditionDef condition, bool asActivationRestriction) => condition switch
    {
        ConditionDef.SourceWasCastByYou or ConditionDef.SourceInZone or ConditionDef.LandEnteredUnderYourControl => true,
        ConditionDef.SourceCardType or ConditionDef.DepartingPermanent or ConditionDef.DamageToDepartingPermanent
            or ConditionDef.DepartedWithout => true,
        ConditionDef.NoManaSpentOnTriggeringSpell or ConditionDef.TriggeringSpellWasKicked or ConditionDef.SourceSuspected or ConditionDef.PreviousTurn
            or ConditionDef.NoRingBearer or ConditionDef.ChoseOtherRingBearer => true,
        // CR 603.4, 602.5b. This wording has a game as an intervening condition on a trigger and as an activation restriction.
        ConditionDef.CountAtLeast { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.OpponentLifeLost } } =>
            !asActivationRestriction,
        ConditionDef.CountAtLeast { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourCreatureDeaths } } => true,
        ConditionDef.Joined joined => NeedsIntervening(joined.Left, asActivationRestriction)
            || NeedsIntervening(joined.Right, asActivationRestriction),
        _ => false,
    };

    internal const string While = " while ";

    internal static string PrintIntervening(ConditionDef condition, IRenderer renderer)
    {
        var words = renderer.Render(NodeKind.Condition, condition);
        return condition is ConditionDef.DamageToDepartingPermanent { Dealer: not null } ? words : SliceInfo.Lower(words);
    }

    // Qualifications of a declaration are checked only as it happens (CR 508.3, 509.3, 603.2).
    internal static ConditionDef? AtDeclaration(Phrase phrase, int cut) =>
        Condition(phrase.Text[(cut + While.Length)..], phrase.Card) is
            (ConditionDef.CreaturesYouControlTotalPower or ConditionDef.YouControl { AsksOnlyPlayers: true }) and var condition
                ? condition : null;

    internal static string PrintWhile(ConditionDef? condition, IRenderer renderer) => condition is null ? ""
        : While + SliceInfo.Lower(renderer.Render(NodeKind.Condition, condition));

    // No filter says them, so no continuous effect or activation restriction can ask them (CR 602.5b, 611.3a).
    private static bool AsksAtAMoment(ConditionDef condition) => condition switch
    {
        ConditionDef.AnOpponentControlsMoreLands or ConditionDef.YouControlDifferentPowers => true,
        ConditionDef.Joined(var left, var right, _, _) => AsksAtAMoment(left) || AsksAtAMoment(right),
        _ => false,
    };

    // These new conditions have proof in static bonuses. Each other frame needs its own games (CR 602.5b, 603.4, 611.3a).
    private static bool NeedsStaticBonus(ConditionDef condition) => condition switch
    {
        ConditionDef.CitysBlessing or ConditionDef.PlayerCount { Measure: ConditionDef.CountMeasure.Poison } => true,
        ConditionDef.OpponentControls { Negated: true } => true,
        ConditionDef.Joined(var left, var right, _, _) => NeedsStaticBonus(left) || NeedsStaticBonus(right),
        _ => false,
    };
}
