using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TapOrUntapBeforeAttackers() : CastHold(0, beforeAttackers: 40)
{
    internal static bool MayAct(GameContext game)
    {
        var hand = game.Self.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
            if (IsCombatCast(hand[i])) return true;
        var battlefield = game.Self.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            if (battlefield[i] is not Permanent { Definition.Faces: [var face] }) continue;
            for (var j = 0; j < face.Abilities.Count; j++)
                if (face.Abilities[j] is ActivatedAbilityDef activation
                    && TapOrUntapWorth.Affects(activation.Effect, 0)) return true;
        }
        return false;
    }

    internal static bool IsCombatCast(ICard card)
    {
        if (card is not Card { Definition.Faces: [var face] }) return false;
        if (TapOrUntapWorth.Affects(face.Spell?.Effect, 0)) return true;
        for (var i = 0; i < face.Abilities.Count; i++)
            if (EntryChoice(face.Abilities[i])) return true;
        return false;
    }

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (TapOrUntapCast.Worth(ref cast) is { } worth) return worth <= 0;
        if (cast.Card is not Permanent { Definition: { } definition } entrant) return true;
        var abilities = (definition.AnnouncedFace(entrant) ?? definition.Faces[0]).Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (EntryChoice(abilities[i]) && abilities[i] is TriggeredAbilityDef { Targets: [var target] }
                && TapOrUntapCast.Best(cast.Game, target, new TargetChooser(cast.Self, entrant)) > 0) return false;
        return true;
    }

    private static bool EntryChoice(AbilityDef ability) => ability is TriggeredAbilityDef
    {
        When: TriggerDef.EntersSelf or TriggerDef.EntersOrLeavesSelf, If: null,
        Effect: EffectDef.TapOrUntap, Targets.Count: 1,
    };
}
