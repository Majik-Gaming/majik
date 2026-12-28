using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 508.1c, 611.2b–c. A rule about defenders reaches later creatures in a live group.
    /// An explicit group of objects or a target keeps its identity through the duration.</summary>
    public sealed record ForbidAttack(Affected Who, AttackedKinds Attacked, DurationDef Duration, bool Exact = false,
        Affected? AttackingPlayer = null, Affected? ProtectedPlayer = null, ForbidAttack.AttackerPhrase? AttackerWords = null) : EffectDef
    {
        public enum AttackerPhrase { ThatPlayer, They, CreaturesThatPlayerControls, CreaturesTheyControl }

        internal override string? SelfWords => Who.SelfWords;
        internal override IEnumerable<LinkDef> Links => Who.Links.Concat(AttackingPlayer?.Links ?? [])
            .Concat(ProtectedPlayer?.Links ?? []);
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.AttackProtection(this);

        internal bool IsLiveGroup => !Exact && Who is Affected.Each { Filter: ZoneSelector, ManaValue: null };

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var duration = Duration == DurationDef.UntilYourNextTurn ? "DurationDef.UntilYourNextTurn"
                : Duration == DurationDef.UntilEndOfCombat ? "DurationDef.UntilEndOfCombat"
                : Duration == DurationDef.DuringTheirNextTurn ? "DurationDef.DuringTheirNextTurn" : writer.Duration(Duration);
            if (duration is null || Who.SourceIn(writer) is not { } who) return null;
            var attackers = AttackingPlayer?.SourceIn(writer);
            var protectedPlayer = ProtectedPlayer?.SourceIn(writer);
            if (AttackingPlayer is not null && attackers is null || ProtectedPlayer is not null && protectedPlayer is null) return null;
            var args = Exact ? ", Exact: true" : "";
            if (attackers is not null) args += $", AttackingPlayer: {attackers}";
            if (protectedPlayer is not null) args += $", ProtectedPlayer: {protectedPlayer}";
            if (AttackerWords is { } words) args += $", AttackerWords: EffectDef.ForbidAttack.AttackerPhrase.{words}";
            return writer.Using("Majik.Core.Layers", $"new EffectDef.ForbidAttack({who}, {KindsSource(Attacked)}, {duration}{args})");
        }

        internal static string KindsSource(AttackedKinds kinds) => kinds switch
        {
            AttackedKinds.Any => "AttackedKinds.Any",
            AttackedKinds.Player | AttackedKinds.Planeswalker => "AttackedKinds.Player | AttackedKinds.Planeswalker",
            _ => $"AttackedKinds.{kinds}",
        };

        internal override ValueTask Resolve(EffectContext context)
        {
            var caster = context.Controller;
            if (caster.Game?.Services.Effects is not { } effects) return ValueTask.CompletedTask;
            var player = PlayerOf(ProtectedPlayer, context);
            var attackerController = PlayerOf(AttackingPlayer, context);
            if (ProtectedPlayer is not null && player is null || AttackingPlayer is not null && attackerController is null
                || Duration == DurationDef.DuringTheirNextTurn && attackerController is null) return ValueTask.CompletedTask;
            if (IsLiveGroup && Who is Affected.Each group)
                effects.Register(RuleEffects.ForbidsAttackFor(group.Filter, null, caster, Attacked, Duration,
                    attackerController, player), context.Resolution);
            else
            {
                var recipients = Who.Resolve(context);
                using var change = Affecting.ChangeTogether(recipients);
                foreach (var recipient in recipients)
                    if (recipient is Permanent { IsPresentOnBattlefield: true } permanent)
                        effects.Register(RuleEffects.ForbidsAttackFor(Selector.Source, permanent, caster, Attacked, Duration,
                            attackerController, player), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }

        private static Player? PlayerOf(Affected? who, EffectContext context) =>
            who?.Resolve(context) is [Player { IsInGame: true } player] ? player : null;
    }
}
