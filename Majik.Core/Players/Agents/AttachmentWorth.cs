using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Values moving an attachment from its current bearer using only the public combat state.</summary>
internal static class AttachmentWorth
{
    internal static int Move(GameContext? game, Player you, Permanent source, Permanent bearer)
    {
        if (!AttachmentMove.CanAttach(source, bearer)) return int.MinValue;
        if (source.AttachedTo == bearer) return 0;
        var polarity = CurrentCharacteristics.HasSubtype(source, CardSubtype.Aura)
            && TargetEffect.PermanentAuraPolarity(source) == TargetPolarity.Harmful ? -1 : 1;
        return polarity * (Host(game, you, bearer) - Host(game, you, source.AttachedTo));
    }

    internal static (Permanent? Bearer, int Gain) Best(GameContext game, Player you, Permanent source,
        IReadOnlyList<object> candidates)
    {
        Permanent? best = null;
        var gain = int.MinValue;
        foreach (var candidate in candidates)
        {
            if (candidate is not Permanent bearer) continue;
            var score = Move(game, you, source, bearer);
            if (score <= gain) continue;
            (best, gain) = (bearer, score);
        }
        return (best, gain);
    }

    internal static int? AtResolution(EffectDef effect, EffectContext context, Player you) =>
        effect is not EffectDef.AttachSource attach ? null
        : attach.Move(context) is { } move ? Move(context.Resolution.Game, you, move.Source, move.Bearer)
        : int.MinValue;

    private static int Host(GameContext? game, Player you, Permanent? bearer)
    {
        if (bearer is null) return 0;
        // Use base size so the attachment's own boost does not mask a better bearer.
        var size = bearer.PrintedPowerToughness is { } body
            ? Math.Clamp(body.Power, 0, 8) + Math.Clamp(body.Toughness, 0, 8) : 0;
        var readiness = game?.Combat?.IsAttacking(bearer) == true ? 8
            : bearer.IsTapped ? 0
            : game?.ActivePlayer == you && BlockLegality.CanAttack(bearer, out _) ? 4 : 2;
        return (bearer.Controller == you ? 1 : -1) * (4 + size + readiness);
    }
}
