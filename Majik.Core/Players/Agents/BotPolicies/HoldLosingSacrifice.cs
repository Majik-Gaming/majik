using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with "sacrifices ... of their choice" until the players named give up enough for the card: each gives
/// what they can best spare, so one token of an opponent's stops an edict and one good creature alone invites it
/// (CR 701.21a). A permanent that asks every player as it enters is weighed by what the bot's own side gives, the
/// entrant among it (CR 603.6a).</summary>
internal sealed class HoldLosingSacrifice() : CastHold(101, 101)
{
    // Less than a two-drop costs to give up is never worth a card.
    private const int LeastWorthTaking = 4;

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        // The printed card first, and no lambda here: a card without such words costs the question nothing.
        if ((cast.Card as Card)?.Definition is not { } printed) return false;
        var face = printed.Faces[0];
        if (HasEdict(face.Spell?.Effect) && cast.Definition is { } spell)
            return TakesTooLittle(spell, ref cast);

        var abilities = face.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbilityDef
                {
                    Optional: false, If: null, When: TriggerDef.EntersSelf,
                    Effect: EffectDef.PlayerSacrifices { Who: Drawers.Each { Group: DamagedPlayers.Each } } entering,
                }) continue;
            return SacrificeWorth.OnEntry(entering, cast.Game, cast.Card) < 0;
        }

        return false;
    }

    internal static bool HasEdict(EffectDef? effect)
    {
        if (effect is EffectDef.PlayerSacrifices { Who: Drawers.Each or Drawers.EachOtherPlayer or Drawers.Target }) return true;
        if (effect is not EffectDef.Instructions joined) return false;
        for (var i = 0; i < joined.Steps.Count; i++)
            if (HasEdict(joined.Steps[i])) return true;
        return false;
    }

    private static bool TakesTooLittle(SpellDefinition spell, ref CastHoldQuestion cast)
    {
        if (spell.Effect is not EffectDef.PlayerSacrifices
            && (spell.Effect is not EffectDef.Instructions joined || !SequenceWorth.Supports(joined))) return false;
        var game = cast.Game;
        var card = cast.Card;
        var threshold = Math.Max(SacrificeTradePolicy.CardValue(card), LeastWorthTaking);
        if (spell.TargetRequests.Count == 0) return Value(null) < threshold;
        if (spell.TargetRequests is not [var aimed]) return false;
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
        foreach (var candidate in TargetEvaluator.Candidates(aimed.Spec, game, chooser))
            if (Value(candidate) >= threshold) return false;
        return aimed.MinTargets > 0 || Value(null) < threshold;

        int Value(object? candidate) => spell.Effect is EffectDef.Instructions sequence
            ? SequenceWorth.Of(sequence, game, card, candidate)
            : spell.Effect is EffectDef.PlayerSacrifices edict
                ? (candidate is not null ? edict.InstructionTargetValue(game, candidate).GetValueOrDefault()
                    : edict.InstructionValue(game, card, null)) : 0;
    }
}
