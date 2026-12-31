using System.Collections.Immutable;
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
    }

    /// <summary>A whole declaration or one of its attacked targets (CR 508.3b, 508.3d–e).</summary>
    public sealed record DeclaredGroup(DeclaredGroupForm Form, ObjectFilter? With = null, int AtLeast = 1) : TriggerDef
    {
        internal override Players.Agents.CombatForecastRule CombatForecast => Players.Agents.DeclaredGroupValue.Instance;

        internal override string Words => CardText.Families.DeclaredGroupTriggerFamily.Body(this);

        internal bool NamesPlayer => Form is DeclaredGroupForm.YouAttackPlayer or DeclaredGroupForm.YourCreaturesAttackPlayer
            or DeclaredGroupForm.OpponentAttacksYourPlaneswalker or DeclaredGroupForm.PlayerIsAttacked;

        internal override Referent Referent => NamesPlayer ? Referent.TriggeringPlayer : Referent.None;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            Form == DeclaredGroupForm.EquippedCreatureAndOthers
                ? new EventTriggerCondition<AttackersDeclaredEvent>((declaration, ability) => Equipped(declaration, ability))
                : new EventTriggerCondition<AttackedTargetEvent>((partition, ability) => AtTarget(partition, ability, builtFor));

        private bool Equipped(AttackersDeclaredEvent declaration, ITriggeredAbility ability)
        {
            if (ability.Source is not Permanent { AttachedTo: { } host } || declaration.DeclaredObjects.Count <= AtLeast
                || !declaration.DeclaredObjects.Any(attacker => attacker.Object == host.Ref)) return false;
            if (ability is TriggeredAbility firing) firing.SetTriggeringObjects(declaration.DeclaredObjects);
            return true;
        }

        private bool AtTarget(AttackedTargetEvent group, ITriggeredAbility ability, Player builtFor)
        {
            var you = Triggers.You(ability, builtFor);
            var actor = group.Declaration.Combat.AttackingPlayer;
            if (!MatchesSide(actor, group.Target, you) || group.Attackers.Length < AtLeast) return false;
            var matched = group.Attackers;
            if (With is { } filter)
            {
                var subject = new WatchedSubject(filter, TriggerPlayer.You, false, null);
                var source = ability.Source as Permanent;
                var matches = ImmutableArray.CreateBuilder<TriggeringObject>();
                foreach (var item in matched)
                    if (item.OnTheBattlefield is { } attacker && subject.Matches(attacker, source, you, atDeclaration: true))
                        matches.Add(item);
                if (matches.Count < AtLeast) return false;
                matched = matches.ToImmutable();
            }
            if (ability is TriggeredAbility firing)
            {
                if (NamesPlayer)
                    firing.SetTriggeringPlayer(Form == DeclaredGroupForm.OpponentAttacksYourPlaneswalker ? actor : group.Target as Player);
                firing.SetTriggeringObjects(matched);
            }
            return true;
        }

        internal bool MatchesSide(Player actor, object target, Player you) => Form switch
        {
            DeclaredGroupForm.YouAttackPlayer or DeclaredGroupForm.YourCreaturesAttackPlayer => actor == you && target is Player,
            DeclaredGroupForm.PlayerIsAttacked => target is Player,
            DeclaredGroupForm.CreaturesAttackYou => target == you,
            DeclaredGroupForm.OpponentAttacksYou => ContextOpponents.AreOpposed(you, actor) && target == you,
            DeclaredGroupForm.OpponentAttacksYourPlaneswalker => ContextOpponents.AreOpposed(you, actor)
                && target is Permanent { Controller: var controller } walker && controller == you && walker.IsEffectivePlaneswalker(),
            _ => false,
        };
    }
}
