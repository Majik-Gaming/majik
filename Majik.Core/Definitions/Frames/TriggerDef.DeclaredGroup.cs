using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    public enum DeclaredGroupForm
    {
        YouAttackPlayer,
        YourCreaturesAttackPlayer,
        PlayerIsAttacked,
        CreaturesAttackYou,
        OpponentAttacksYou,
        OpponentAttacksYourPlaneswalker,
        EquippedCreatureAndOthers,
        SourceAndOthers,
        YouAttackWithSourceAndAnother,
        PlayerAttacksWith,
        OpponentsCreaturesAttack,
        YouAttackWithExactly,
    }

    /// <summary>A whole declaration or one of its attacked targets (CR 508.3a–e).</summary>
    public sealed record DeclaredGroup(DeclaredGroupForm Form, ObjectFilter? With = null, int AtLeast = 1) : TriggerDef
    {
        public string? PrintedReference { get; init; }
        public bool SaysWhen { get; init; }

        internal override Players.Agents.CombatForecastRule CombatForecast => Players.Agents.DeclaredGroupValue.Instance;
        internal override string Words => CardText.Families.DeclaredGroupTriggerFamily.Body(this);
        internal override string? PrintedSourceReference => PrintedReference;

        internal bool NamesPlayer => Form is DeclaredGroupForm.YouAttackPlayer or DeclaredGroupForm.YourCreaturesAttackPlayer
            or DeclaredGroupForm.OpponentAttacksYourPlaneswalker or DeclaredGroupForm.PlayerIsAttacked
            or DeclaredGroupForm.PlayerAttacksWith;

        internal bool IsWhole => IsCompanionGroup || Form is DeclaredGroupForm.PlayerAttacksWith
            or DeclaredGroupForm.OpponentsCreaturesAttack or DeclaredGroupForm.YouAttackWithExactly;

        internal bool IsCompanionGroup => Form is DeclaredGroupForm.EquippedCreatureAndOthers
            or DeclaredGroupForm.SourceAndOthers or DeclaredGroupForm.YouAttackWithSourceAndAnother;

        internal bool ByYou => Form is DeclaredGroupForm.YouAttackPlayer or DeclaredGroupForm.YourCreaturesAttackPlayer
            or DeclaredGroupForm.SourceAndOthers or DeclaredGroupForm.YouAttackWithSourceAndAnother
            or DeclaredGroupForm.YouAttackWithExactly;

        internal override Referent Referent => IsCompanionGroup && PrintedReference is not null ? Referent.Source
            : NamesPlayer ? Referent.TriggeringPlayer : Referent.None;

        internal DeclaredAttackCount Count => new(AtLeast, With is { } what
            ? new WatchedSubject(what, ByYou ? TriggerPlayer.You : TriggerPlayer.APlayer, false, null) : null,
            Exact: Form == DeclaredGroupForm.YouAttackWithExactly);

        internal Permanent? Required(Permanent? source) =>
            Form == DeclaredGroupForm.EquippedCreatureAndOthers ? source?.AttachedTo : IsCompanionGroup ? source : null;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => IsWhole
            ? new EventTriggerCondition<AttackersDeclaredEvent>((declaration, ability) =>
                Match(declaration.Combat.AttackingPlayer, null, declaration.DeclaredObjects, ability, builtFor))
            : new EventTriggerCondition<AttackedTargetEvent>((partition, ability) =>
                Match(partition.Declaration.Combat.AttackingPlayer, partition.Target, partition.Attackers, ability, builtFor));

        private bool Match(Player actor, object? target, IReadOnlyList<TriggeringObject> attackers, ITriggeredAbility ability,
            Player builtFor)
        {
            var you = Triggers.You(ability, builtFor);
            if (!MatchesSide(actor, target, you)) return false;
            var bearer = ability.Source as Permanent;
            var required = Required(bearer);
            if (required is null && IsCompanionGroup) return false;
            var firing = ability as TriggeredAbility;
            var effect = firing?.Definition?.Effect;
            if (!Count.TryBind(attackers, bearer, you, required?.Ref, firing,
                collect: !IsWhole || Form == DeclaredGroupForm.EquippedCreatureAndOthers
                    || effect is not null && CardText.Families.TurnChangeRows.Of(effect) is { Who: Affected.DeclaredAttackers },
                amount: effect is not null && (effect.EventAmountNeeds & CardText.Families.TriggerOffer.AttackersAmount) != 0)) return false;
            if (NamesPlayer) firing?.SetTriggeringPlayer(NamedPlayer(actor, target));
            return true;
        }

        internal Player? NamedPlayer(Player actor, object? target) =>
            Form is DeclaredGroupForm.OpponentAttacksYourPlaneswalker or DeclaredGroupForm.PlayerAttacksWith ? actor : target as Player;

        internal bool MatchesSide(Player actor, object? target, Player you) => Form switch
        {
            DeclaredGroupForm.YouAttackPlayer or DeclaredGroupForm.YourCreaturesAttackPlayer => actor == you && target is Player,
            DeclaredGroupForm.PlayerIsAttacked => target is Player,
            DeclaredGroupForm.CreaturesAttackYou => target == you,
            DeclaredGroupForm.OpponentAttacksYou => ContextOpponents.AreOpposed(you, actor) && target == you,
            DeclaredGroupForm.OpponentAttacksYourPlaneswalker => ContextOpponents.AreOpposed(you, actor)
                && target is Permanent { Controller: var controller } walker && controller == you && walker.IsEffectivePlaneswalker(),
            DeclaredGroupForm.SourceAndOthers or DeclaredGroupForm.YouAttackWithSourceAndAnother
                or DeclaredGroupForm.YouAttackWithExactly => actor == you,
            DeclaredGroupForm.OpponentsCreaturesAttack => ContextOpponents.AreOpposed(you, actor),
            DeclaredGroupForm.EquippedCreatureAndOthers or DeclaredGroupForm.PlayerAttacksWith => true,
            _ => false,
        };
    }
}
