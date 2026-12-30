using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>CR 301.5, 303.4a. Judge a new attachment on each public candidate using the same selector as the live effect.</summary>
internal sealed class StaticBearerPolicy(Permanent source, Player you, ContinuousEffectDef[] effects)
{
    internal static StaticBearerPolicy? For(GameContext game, TargetRequest? request)
    {
        if (request is null || request.CopyRetarget is not null) return null;
        return Of(request.EquipSource ?? game.Stack.LatestCastBy(game.Self)?.Card, game.Self);
    }

    internal static StaticBearerPolicy? Of(ICard? card, Player you)
    {
        if (card is not Permanent { Definition.Faces: [var face, ..] } source) return null;
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is StaticAttachedBonuses
                or AbilityDef.Static { Effect.Affects: AttachedToSelector { Filter: not ObjectFilter.AnyObject } })
                return new(source, you, [.. face.Abilities.SelectMany(AttachedEffects)]);
        return null;
    }

    private static IEnumerable<ContinuousEffectDef> AttachedEffects(AbilityDef ability) => ability switch
    {
        AbilityDef.Static { Effect: { Affects: AttachedToSelector } effect } => [effect],
        StaticAttachedBonuses bonuses => bonuses.Bonuses.Select(bonus => bonus.Effect),
        _ => [],
    };

    internal bool CanShrink => effects.Any(effect => effect.Parts.Any(part => part is LayerPart.PtModify
        { Delta.Toughness: Quantity.Constant { Value: < 0 } }));

    internal bool ScoresEntireAura => source.Definition!.Faces[0].Abilities.All(ability => ability switch
    {
        EnchantCreatureFamily.EnchantCreatureDef => true,
        StaticAttachedBonuses arms => arms.Bonuses.All(Scored),
        AbilityDef.Static bonus => Scored(bonus),
        _ => false,
    });

    private static bool Scored(AbilityDef.Static bonus) => bonus.Effect.Affects is AttachedToSelector
        && bonus.Effect.Parts.All(part => part is LayerPart.PtModify
            { Delta: { Power: Quantity.Constant, Toughness: Quantity.Constant } }
            || part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant }
                && grant.Added.All(ability => ability is AbilityDef.Keyword));

    internal static bool WorthEquipping(GameContext game, EquipActivatedAbility equip)
    {
        if (Of(equip.Source as Permanent, game.Self) is not { } policy) return true;
        if (game.Stack.GetAll().Any(action => action is ActivatedAbility pending && pending.ActivatedFromId == equip.Id))
            return false;
        var spec = equip.TargetCreature.Spec;
        var chooser = new TargetChooser(game.Self, equip.Source);
        return TargetEvaluator.AnyCandidate(spec, TargetEvaluator.Pool(spec, game, chooser), chooser,
            candidate => policy.Score(candidate) > 0);
    }

    internal double Score(object candidate)
    {
        if (candidate is not Permanent { IsPresentOnBattlefield: true, Controller: { } controller } bearer
            || source.AttachedTo == bearer) return 0;
        var (power, toughness, skills) = BonusAt(bearer);
        var side = ContextOpponents.AreOpposed(you, controller) ? -1 : 1;
        var value = Weight(bearer, power, toughness, skills);
        if (source.AttachedTo is { IsPresentOnBattlefield: true, Controller: { } displacedController } displaced)
        {
            var (oldPower, oldToughness, oldSkills) = BonusAt(displaced);
            var displacedSide = ContextOpponents.AreOpposed(you, displacedController) ? -1 : 1;
            return (side * value + displacedSide * Weight(displaced, -oldPower, -oldToughness, -oldSkills)) * 100;
        }
        return side * value * 100;
    }

    private (int Power, int Toughness, int Skills) BonusAt(Permanent bearer)
    {
        var scope = new LiveScope(source, you, you.Game?.Services.Effects) { AtDeclaration = true, ProposedHost = bearer };
        var power = 0;
        var toughness = 0;
        var skills = 0;
        foreach (var effect in effects)
        {
            if (!LiveDefinition.Picks(effect.Affects, scope, bearer)) continue;
            foreach (var part in effect.Parts)
            {
                if (part is LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } })
                    (power, toughness) = (power + p.Value, toughness + t.Value);
                else if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant })
                    skills += grant.Added.OfType<AbilityDef.Keyword>().Count(keyword =>
                        source.AttachedTo == bearer || !bearer.HasEffectiveKeyword(keyword.Name));
            }
        }
        return (power, toughness, skills);
    }

    private static int Weight(Permanent bearer, int power, int toughness, int skills)
    {
        if (toughness < 0 && bearer.IsEffectivelyCreature())
        {
            var next = bearer.GetEffectiveToughness() + toughness;
            if (next <= 0 || next <= bearer.MarkedDamage && !CombatAbilities.HasIndestructible(bearer)) return -20;
        }
        return power + 2 * toughness + 2 * skills;
    }
}
