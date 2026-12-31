using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;

namespace Majik.Core.Players.Agents;

/// <summary>Values moving an attachment from its current bearer using only the public combat state.</summary>
internal static class AttachmentWorth
{
    // One point of the bonus outweighs a few points of size, and one +1/+1 more outweighs a creature that can attack.
    private const int BonusWeight = 10;

    internal static Permanent? HostForHitAura(GameContext ctx, Player caster, TargetRequest request)
    {
        if (request.MaxTargets != 1 || ctx.Stack.BeingCast.LastOrDefault(cast => cast.Caster == caster)?.Card is not
            Permanent { Definition.Faces: [var face, ..] } aura || !CurrentCharacteristics.HasSubtype(aura, CardSubtype.Aura)
            || !face.Abilities.Any(ability => ability is TriggeredAbilityDef
                { When: TriggerDef.AttachedCreatureHitsAPlayer { Attachment: Attachment.Enchanted } }))
            return null;
        Permanent? best = null;
        var bestScore = int.MinValue;
        foreach (var choice in request.LegalCandidates)
        {
            if (choice is not Permanent bearer || bearer.Controller != caster || !bearer.IsEffectivelyCreature()) continue;
            var attacks = BlockLegality.CanAttackAfterUntap(bearer, bearer.ActiveEffects, withHaste: true);
            var connects = false;
            if (attacks)
                foreach (var defender in ctx.AllPlayers)
                    if (CardData.ContextOpponents.AreOpposed(caster, defender) && defender.IsInGame
                        && AttackRewardPolicy.CanHitPlayerUnblocked(bearer, defender))
                    {
                        connects = true;
                        break;
                    }
            var score = (attacks ? 20 : 0) + (connects ? 20 : 0)
                + Math.Clamp(bearer.CombatDamagePower(), 0, 8);
            if (score <= bestScore) continue;
            (best, bestScore) = (bearer, score);
        }
        return best;
    }

    internal static int Move(Player you, Permanent source, Permanent bearer)
    {
        if (!AttachmentMove.CanAttach(source, bearer)) return int.MinValue;
        if (source.AttachedTo == bearer) return 0;
        if (Transform(you, source) is { } transform) return (int)transform.Score(bearer);
        var harmful = HarmsBearer(source);
        var bonus = Bonus(you, source, harmful);
        return Gain(Host(you, bearer, harmful, bonus), CurrentHost(you, source, harmful, bonus), harmful);
    }

    internal static (Permanent? Bearer, int Gain) Best(Player you, Permanent source,
        IReadOnlyList<object> candidates, bool alreadyLegal = false)
    {
        Permanent? best = null;
        var gain = int.MinValue;
        var transform = Transform(you, source);
        var harmful = HarmsBearer(source);
        var bonus = Bonus(you, source, harmful);
        var current = source.AttachedTo;
        int? oldScore = null;
        foreach (var candidate in candidates)
        {
            if (candidate is not Permanent bearer || !alreadyLegal && !AttachmentMove.CanAttach(source, bearer)) continue;
            var score = transform is not null ? (int)transform.Score(bearer)
                : bearer == current ? 0
                : Gain(Host(you, bearer, harmful, bonus), oldScore ??= CurrentHost(you, source, harmful, bonus), harmful);
            if (score <= gain) continue;
            (best, gain) = (bearer, score);
        }
        return (best, gain);
    }

    internal static int? AtResolution(EffectDef effect, EffectContext context, Player you) =>
        effect is not EffectDef.AttachSource attach ? null
        : attach.Move(context) is { } move ? Move(you, move.Source, move.Bearer)
        : int.MinValue;

    internal static bool PaysForCreatedBearer(EffectDef.CreateCreatureTokens tokens, EffectContext context, Player payer, int price)
    {
        if (context.Controller != payer) return false;
        var body = 1 + (tokens.Power + tokens.Toughness + tokens.Keywords.Count) / 2d;
        if (context.Source is not { } source || !context.Resolution.SourceIsStillThatPermanent(source)
            || !CurrentCharacteristics.HasSubtype(source, CardSubtype.Equipment)
            || StaticBearerPolicy.Of(source, payer, includeUnconditional: true) is not { } bonus)
            return body >= price;
        var attachment = bonus.ValueOnCreatedToken(tokens);
        if (source.AttachedTo is { Controller: { } controller } old)
            attachment += (controller == payer ? -1 : 1) * bonus.ValueAt(old);
        return body + attachment / 4d >= price;
    }

    // An Aura that transforms helps one creature and harms another. An Equipment helps its bearer, so of two
    // creatures that get the same from it the better attacker carries it, as with any other bonus.
    private static StaticBearerPolicy? Transform(Player you, Permanent source) =>
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Aura)
        && StaticBearerPolicy.Of(source, you) is { Transforms: true } transform ? transform : null;

    private static bool HarmsBearer(Permanent source) => CurrentCharacteristics.HasSubtype(source, CardSubtype.Aura)
        && TargetEffect.PermanentAuraPolarity(source) == TargetPolarity.Harmful;

    private static int Gain(int next, int current, bool harmful) => harmful ? current - next : next - current;

    // CR 611.3a. A bonus that asks about its bearer is worth something else on each creature; any other is the same everywhere.
    private static StaticBearerPolicy? Bonus(Player you, Permanent source, bool harmful) =>
        harmful ? null : StaticBearerPolicy.Of(source, you);

    private static int CurrentHost(Player you, Permanent source, bool harmful, StaticBearerPolicy? bonus) =>
        source.AttachedTo is { } bearer ? Host(you, bearer, harmful, bonus, DetachedSize(source, bearer)) : 0;

    // CR 613.4, 700.9. Read a public projection with only this attachment's link removed. The projected
    // size is never cached as live; counters, copy values and the other continuous effects still apply.
    private static ObjectCharacteristics? DetachedSize(Permanent source, Permanent bearer)
    {
        if (source.Controller?.Game is not { } game) return null;
        var capture = LegacyBoard.CaptureForCombat(game);
        var board = capture.Board;
        if (board.Find(source.Ref) is not { } row) return null;
        var detached = new BoardState(board.Objects.SetItem(board.IndexOf(source.Ref), row with { AttachedTo = null }), board.Players)
        {
            ActivePlayer = board.ActivePlayer,
            CreatureTypes = board.CreatureTypes,
            TeamsByPlayer = board.TeamsByPlayer,
            HiddenZoneCounts = board.HiddenZoneCounts,
        };
        if (!LayerEngine.Compute(detached, capture.Effects).TryGet(bearer.Ref, out var size)) return null;
        if (capture.OpaqueParts == 0) return size;
        // Legacy parts can read live values even in a projection. Apply only the projected difference to the live size.
        if (!capture.Compute().TryGet(bearer.Ref, out var worn)) return null;
        return size with
        {
            Power = bearer.GetEffectivePower() + size.Power - worn.Power,
            Toughness = bearer.GetEffectiveToughness() + size.Toughness - worn.Toughness,
        };
    }

    private static int Host(Player you, Permanent bearer, bool harmful, StaticBearerPolicy? bonus,
        ObjectCharacteristics? withoutAttachment = null)
    {
        var given = bonus?.ValueAt(bearer) ?? 0;
        // It does nothing for this creature, and the card does nothing else.
        if (given <= 0 && bonus is { ScoresWholeCard: true }) return 0;
        var power = withoutAttachment?.Power ?? bearer.GetEffectivePower();
        var toughness = withoutAttachment?.Toughness ?? bearer.GetEffectiveToughness();
        // A harmful Aura is worth most on the creature that hits hardest, not on a wall of the same size.
        var size = Math.Clamp(power, 0, 8) * (harmful ? 3 : 1) + Math.Clamp(toughness, 0, 8);
        // A lasting restriction matters to a combat bonus. A tap or summoning sickness does not change the
        // long-term bearer. For a harmful Aura, its own combat restriction must not devalue its victim.
        var role = harmful ? 4 : BlockLegality.CanAttackAfterUntap(bearer, bearer.ActiveEffects, withHaste: true)
            && !StandingDamageForecast.HurtsNobody(bearer) ? 24
            : !CombatAbilities.HasCantBlock(bearer) && bearer.ActiveEffects?.HasRestriction(bearer, CombatRestriction.CannotBlock) != true
                ? 4 : 0;
        return (bearer.Controller == you ? 1 : -1) * (role == 0 ? 0 : role + size + BonusWeight * given);
    }
}
