using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public enum DeclarationAction { Attack, Block, BeBlocked }

public enum AttackPlayer { You, Chosen }

/// <summary>One instruction to maximize under CR 508.1d or 509.1c. A block identifies an attacker;
/// being blocked identifies each eligible blocker. A directed attack names a player (CR 508.1b).</summary>
public sealed record DeclarationRequirement(DeclarationAction Action, DurationDef Lasts,
    Affected? Opposite = null, AttackPlayer? Player = null, ObjectFilter? Eligible = null) : IDefinitionData
{
    internal string? SourceIn(DefinitionSourceWriter writer)
    {
        if (writer.Duration(Lasts) is not { } duration) return null;
        var opposite = Opposite?.SourceIn(writer);
        var eligible = Eligible is null ? null : writer.Filter(Eligible);
        if (Opposite is not null && opposite is null || Eligible is not null && eligible is null) return null;
        var creature = opposite is null ? "" : $", Opposite: {opposite}";
        var player = Player is null ? "" : $", Player: AttackPlayer.{Player}";
        var filter = eligible is null ? "" : $", Eligible: {eligible}";
        return $"new DeclarationRequirement(DeclarationAction.{Action}, {duration}{creature}{player}{filter})";
    }
}

public abstract partial record EffectDef
{
    public sealed partial record RestrictCombat
    {
        internal static RestrictCombat Requires(Affected who, DeclarationRequirement duty) =>
            new(who, default, requirement: duty);

        private void RegisterRequirement(DeclarationRequirement duty, EffectContext context)
        {
            var player = duty.Player switch
            {
                AttackPlayer.You => context.Controller,
                AttackPlayer.Chosen => context.ChosenPlayer,
                _ => null,
            };
            if (duty.Player is not null && player is null) return;
            var opposite = duty.Opposite?.Resolve(context);
            if (duty.Opposite is not null && opposite is not [Permanent]) return;

            RuleChange change = duty.Action switch
            {
                DeclarationAction.Attack when player is not null => new RuleChange.MustAttackPlayer(player.Ref),
                DeclarationAction.Attack => new RuleChange.MustAttack(),
                DeclarationAction.Block => new RuleChange.RequireBlock(BlockSide.Blocker, ((Permanent)opposite![0]).Ref),
                DeclarationAction.BeBlocked => new RuleChange.RequireBlock(BlockSide.Attacker, Filter: duty.Eligible),
                _ => throw new InvalidOperationException("Unknown declaration action."),
            };
            if (Who is Affected.Each { Filter: ZoneSelector filter, OfDefendingPlayer: false, ManaValue: null })
            {
                // A rules-only effect keeps the set live under CR 611.2c.
                context.Controller.Game?.Services.Effects.Register(
                    RuleEffects.RequireDeclaration(change, duty.Lasts, filter, context.Controller));
                return;
            }

            var group = Who.Resolve(context);
            using var batch = Affecting.ChangeTogether(group);
            foreach (var pick in group)
                if (pick is Permanent { IsPresentOnBattlefield: true } permanent)
                    (permanent.Controller?.Game?.Services.Effects ?? permanent.ActiveEffects)?.Register(
                        player is not null && duty.Lasts == DurationDef.UntilEndOfCombat
                            ? RuleEffects.MustAttackPlayerThisCombat(permanent, player)
                            : RuleEffects.RequireDeclaration(change, duty.Lasts, permanent));
        }
    }
}
