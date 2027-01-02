using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>CR 301.5, 303.4a. Judge a new attachment on each public candidate using the same selector as the live effect.</summary>
internal sealed class StaticBearerPolicy(Permanent source, Player you, ContinuousEffectDef[] effects,
    RuleEffects.StaticCombatRule[] rules, bool givesToAVictim = false, bool goads = false)
{
    private const int KeywordPoints = 2;

    // CR 508.1k, 611.3a. A bonus for an attacking creature is worth what it gives in the attack.
    private readonly (ContinuousEffectDef Effect, Selector InAttack)[] _arms = [.. effects.Select(effect =>
        (effect, (Selector)Selector.AttachedToMatching(InAttack(((AttachedToSelector)effect.Affects).Filter))))];

    private readonly StaticTransformPolicy? _transform = effects.Any(StaticTransformPolicy.Scores)
        ? new(source, you, effects) : null;

    internal bool Transforms => _transform is not null;

    internal static StaticBearerPolicy? For(GameContext game, TargetRequest? request)
    {
        if (request is null || request.CopyRetarget is not null) return null;
        // An ability aimed while an Aura waits on the stack is not that Aura.
        return Of(request.EquipSource ?? (request.SourceIsSpell == false ? null : game.Stack.LatestCastBy(game.Self)?.Card), game.Self);
    }

    internal static StaticBearerPolicy? Of(ICard? card, Player you, bool includeUnconditional = false)
    {
        if (card is not Permanent { Definition.Faces: [var face, ..] } source) return null;
        // CR 303.4a. An Aura that stops its bearer (it can't attack, it doesn't untap) is for an opponent's permanent. The
        // ability it gives is that player's way out, never a reason to stop one of the bot's own. An Equipment is attached only
        // to a creature its controller has (CR 702.6a), so what it gives counts against what it stops.
        var givesToAVictim = !CurrentCharacteristics.HasSubtype(source, CardSubtype.Equipment) && face.Abilities.Any(static ability => ability is AbilityDef.Static bonus && GrantsActivation(bonus))
            && face.Abilities.Any(static ability => ability is RuleEffects.StaticCombatRule { Affects: AttachedToSelector })
            && TargetEffect.PermanentAuraPolarity(source) == TargetPolarity.Harmful;
        // What it does to the bearer is not all known here: the polarity decides, as for the same Aura without the ability.
        if (givesToAVictim && face.Abilities.Any(static ability =>
                ability is RuleEffects.StaticCombatRule { Affects: AttachedToSelector } rule && !ScoresRules(rule))) return null;
        var goads = false;
        var scores = false;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is RuleEffects.GoadDesignation { Definition.Affects: AttachedToSelector, Characteristics.Count: > 0 })
                goads = true;
            // An Aura that makes a land a Swamp has a guard on its bearer too, but nothing this score knows.
            if (face.Abilities[i] is StaticAttachedBonuses
                || face.Abilities[i] is RuleEffects.StaticCombatRule rule && ScoresRules(rule)
                || face.Abilities[i] is AbilityDef.Static { Effect.Affects: AttachedToSelector attached } bonus
                    && (StaticTransformPolicy.Scores(bonus.Effect)
                        || (includeUnconditional || attached.Filter is not ObjectFilter.AnyObject || GrantsActivation(bonus))
                            && Scored(bonus)))
                scores = true;
        }
        return scores || goads ? new(source, you, [.. face.Abilities.SelectMany(AttachedEffects)],
            [.. face.Abilities.OfType<RuleEffects.StaticCombatRule>().Where(ScoresRules)], givesToAVictim, goads) : null;
    }

    private static IEnumerable<ContinuousEffectDef> AttachedEffects(AbilityDef ability) => ability switch
    {
        AbilityDef.Static { Effect: { Affects: AttachedToSelector } effect } => [effect],
        StaticAttachedBonuses bonuses => bonuses.Bonuses.Select(bonus => bonus.Effect),
        RuleEffects.StaticCombatRule rule when ScoresRules(rule) => rule.EntryStatics.Select(bonus => bonus.Effect),
        RuleEffects.GoadDesignation { Definition.Affects: AttachedToSelector, Characteristics.Count: > 0 } goad =>
            goad.EntryStatics.Select(bonus => bonus.Effect),
        _ => [],
    };

    internal bool CanShrink => Transforms || effects.Any(effect => effect.Parts.Any(part => part is LayerPart.PtModify
        { Delta.Toughness: Quantity.Constant { Value: < 0 } }));

    /// <summary>Whether the score knows all the card does once it is attached. An ability it doesn't know can be the reason to play it.</summary>
    internal bool ScoresWholeCard => source.Definition!.Faces[0].Abilities.All(ability => ability switch
    {
        EnchantCreatureFamily.EnchantCreatureDef or EquipDef or AbilityDef.Keyword { Name: "Flash" } => true,
        StaticAttachedBonuses arms => arms.Bonuses.All(Scored),
        RuleEffects.StaticCombatRule rule => ScoresRules(rule) && rule.EntryStatics.All(Scored),
        AbilityDef.Static bonus => Scored(bonus),
        _ => false,
    });

    private static bool ScoresRules(RuleEffects.StaticCombatRule rule) =>
        rule.Affects is AttachedToSelector && rule.Changes.All(StaticDeclarationPolicy.ScoresAttachmentChange);

    private static bool Scored(AbilityDef.Static bonus) => bonus.Effect.Affects is AttachedToSelector
        && (StaticTransformPolicy.Scores(bonus.Effect) || bonus.Effect.Parts.All(part => part is LayerPart.PtModify
            { Delta: { Power: Quantity.Constant, Toughness: Quantity.Constant } }
            || part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant }
                && grant.Added.All(ability => ability is AbilityDef.Keyword or ActivatedAbilityDef)));

    private static bool GrantsActivation(AbilityDef.Static bonus) => bonus.Effect.Parts.Any(part =>
        part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant }
        && grant.Added.Any(ability => ability is ActivatedAbilityDef));

    /// <summary>What the bonus is worth on this creature of the source's controller, now or once it is attached there.</summary>
    internal int ValueAt(Permanent bearer)
    {
        if (source.AttachedTo != bearer) return ValueOn(bearer, opposed: false);
        if (_transform?.Compare(bearer, attached: false, out var detached) == true)
            return detached.Dies ? -Death(bearer) : Weight(detached.Power, detached.Toughness, detached.Skills)
                + RuleValue(bearer, detached.Power, detached.Toughness, alreadyAttached: true);
        var (power, toughness, skills) = BonusAt(bearer, CanAttack(bearer));
        // The creature that lives only by the bonus dies when it moves away (CR 704.5f, 704.5g).
        return Dies(bearer, -toughness) ? -Death(bearer)
            : Weight(power, toughness, skills) + RuleValue(bearer, power, toughness, alreadyAttached: true);
    }

    // A token still to be created has no live characteristics. Quote only unconditional
    // printed bonuses and discount any abilities it already has.
    internal int ValueOnCreatedToken(EffectDef.CreateCreatureTokens tokens)
    {
        var power = 0;
        var toughness = 0;
        var skills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var effect in effects)
        {
            if (effect.Affects is not AttachedToSelector { Filter: ObjectFilter.AnyObject }) continue;
            foreach (var part in effect.Parts)
            {
                if (part is LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } })
                    (power, toughness) = (power + p.Value, toughness + t.Value);
                else if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant })
                    foreach (var keyword in grant.Added.OfType<AbilityDef.Keyword>())
                        skills.Add(keyword.Name);
            }
        }
        skills.ExceptWith(tokens.Keywords);
        return tokens.Toughness + toughness <= 0 ? -Weight(tokens.Power, tokens.Toughness, KeywordPoints * tokens.Keywords.Count)
            : Weight(power, toughness, KeywordPoints * skills.Count);
    }

    internal double Score(object candidate)
    {
        if (candidate is not Permanent { IsPresentOnBattlefield: true, Controller: { } controller } bearer
            || source.AttachedTo == bearer) return 0;
        var opposed = ContextOpponents.AreOpposed(you, controller);
        var value = opposed ? -ValueOn(bearer, opposed: true) : ValueOn(bearer, opposed: false);
        if (source.AttachedTo is { IsPresentOnBattlefield: true, Controller: { } displacedController } displaced)
            value -= ContextOpponents.AreOpposed(you, displacedController) ? -ValueAt(displaced) : ValueAt(displaced);
        return opposed && value > 0 ? Harm(value, bearer) : value * 100;
    }

    /// <summary>The opposing creature that is sacrificed when it becomes the target dies, whatever the bonus is (CR 603.2, 701.21a).</summary>
    internal static double ScoreOfRemoving(Permanent bearer) => Harm(-Death(bearer), bearer);

    // Of two opposing creatures it harms alike, the stronger one; a creature of its own it helps as much comes first.
    private static double Harm(int value, Permanent bearer) => value * 100 - (75 - Math.Clamp(bearer.GetEffectivePower(), 0, 25));

    // More than any bonus, and the more the bigger the creature is.
    private static int Death(Permanent bearer) => -20 - Math.Max(0, bearer.GetEffectivePower()) - Math.Max(0, bearer.GetEffectiveToughness());

    private int ValueOn(Permanent bearer, bool opposed)
    {
        if (_transform?.Compare(bearer, attached: true, out var attached) == true)
        {
            if (attached.Dies) return Death(bearer);
            var worth = Weight(attached.Power, attached.Toughness, attached.Skills);
            // A little more toughness for the power of its own creature is no gift.
            if (!opposed && attached is { Power: < 0, Skills: <= 0 }) worth = Math.Min(worth, 0);
            return worth + RuleValue(bearer, attached.Power, attached.Toughness, alreadyAttached: false);
        }
        // Outside combat it has to live with the bonus as it is now (CR 704.5f, 704.5g).
        if (Dies(bearer, BonusAt(bearer, attacking: false).Toughness)) return Death(bearer);
        var (power, toughness, skills) = BonusAt(bearer, CanAttack(bearer));
        // A creature can't lose power it doesn't have, and one that lives and hits harder is no loss to an opponent.
        power = Math.Max(power, -Math.Max(0, bearer.GetEffectivePower()));
        var value = Weight(power, toughness, skills);
        return (opposed && power > 0 ? Math.Max(value, power) : value)
            + RuleValue(bearer, power, toughness, alreadyAttached: false);
    }

    private int RuleValue(Permanent bearer, int power, int toughness, bool alreadyAttached)
    {
        var scope = new LiveScope(source, you, you.Game?.Services.Effects) { AtDeclaration = true, ProposedHost = bearer };
        var worth = StaticDeclarationPolicy.AttachmentValue(bearer, scope, rules, power, toughness, alreadyAttached);
        if (!goads || you.Game is not { } game || bearer.Controller is not { } controller) return worth;
        if (!ContextOpponents.AreOpposed(you, controller)) return worth - 1;
        var attackPower = Math.Max(0, bearer.CombatDamagePower() + (alreadyAttached ? 0 : power));
        return worth - GoadTargetPolicy.Value(you, bearer, game.Players, attackPower, alreadyAttached);
    }

    internal static bool CanAttack(Permanent bearer) => bearer.IsEffectivelyCreature() && !bearer.HasEffectiveKeyword("Defender");

    private static ObjectFilter InAttack(ObjectFilter filter) => filter switch
    {
        ObjectFilter.IsAttackingNow => ObjectFilter.Any,
        ObjectFilter.And(var a, var b) => InAttack(a) & InAttack(b),
        ObjectFilter.Or(var a, var b) => InAttack(a) | InAttack(b),
        ObjectFilter.Not(var a) => !InAttack(a),
        _ => filter,
    };

    private (int Power, int Toughness, int Skills) BonusAt(Permanent bearer, bool attacking)
    {
        var scope = new LiveScope(source, you, you.Game?.Services.Effects) { AtDeclaration = true, ProposedHost = bearer };
        var power = 0;
        var toughness = 0;
        var skills = 0;
        foreach (var (effect, inAttack) in _arms)
        {
            if (!LiveDefinition.Picks(attacking ? inAttack : effect.Affects, scope, bearer)) continue;
            foreach (var part in effect.Parts)
            {
                if (part is LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } })
                    (power, toughness) = (power + p.Value, toughness + t.Value);
                else if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant })
                {
                    skills += KeywordPoints * grant.Added.OfType<AbilityDef.Keyword>().Count(keyword =>
                        source.AttachedTo == bearer || !bearer.HasEffectiveKeyword(keyword.Name));
                    if (!givesToAVictim)
                        skills += grant.Added.OfType<ActivatedAbilityDef>().Sum(ability => GrantedActivationWorth.On(ability, bearer));
                }
            }
        }
        return (power, toughness, skills);
    }

    private static bool Dies(Permanent bearer, int toughness)
    {
        if (toughness >= 0 || !bearer.IsEffectivelyCreature()) return false;
        var next = bearer.GetEffectiveToughness() + toughness;
        return next <= 0 || next <= bearer.MarkedDamage && !CombatAbilities.HasIndestructible(bearer);
    }

    private static int Weight(int power, int toughness, int skills) => power + 2 * toughness + skills;
}
