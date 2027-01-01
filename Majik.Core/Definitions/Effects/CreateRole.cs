using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "Create a [name] Role token attached to [a creature]" (CR 111.10j to 111.10r, 303.7): the ability's controller creates
    /// each Role already attached to the creature <paramref name="Host"/> names for it as the ability resolves. It is never
    /// cast, and nothing is targeted by the token itself: the creature is this ability's target, its source, or the creature
    /// the event named. With no such creature, or one it can't enchant, no token is created (CR 303.4i, 608.2b). A player
    /// keeps one Role on a creature, the newest (CR 303.7a, 704.5z): that is the game's rule and no part of this.
    /// </summary>
    /// <param name="Role">The predefined Role token.</param>
    /// <param name="Host">The creature it is created attached to.</param>
    public sealed record CreateRole(PredefinedToken Role, Affected Host) : EffectDef
    {
        public PredefinedToken Role { get; } = Role is { IsAura: true } ? Role
            : throw new ArgumentException($"Only a Role token is created attached to a creature (CR 111.10), not {Role}.", nameof(Role));

        internal override string? SelfWords => Host.SelfWords;

        internal override int? JoinedTargetSlot => (Host as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) => Host is Affected.Target target
            ? this with { Host = target with { Slot = slot } } : null;

        internal override Affected? PermanentForFollowingStep() => Host;

        internal override string? PermanentStepWords(string name, bool rider) => CreateRoleRow.Print(Role, name);

        internal override bool HasInstructionValue => true;

        // CR 303.4i: no creature, no Role. One that helps is of use only on a creature of the caster's.
        internal override Func<SpellEmptinessProbe, bool> WouldChangeSpell => probe =>
            (Role == PredefinedToken.CursedRole ? probe.Ctx.AllPlayers : [probe.Caster]).Any(player =>
                player.Zones.Battlefield.CardsView.Any(card =>
                    card is Permanent { IsPresentOnBattlefield: true } creature && creature.IsEffectivelyCreature()));

        internal override void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth) => worth.Attach(this);

        internal override ValueTask Resolve(EffectContext context)
        {
            var hosts = Host.Resolve(context);
            if (Host is Affected.Target { Distributive: true })
                return TokenFactory.CreateRolesAsync(Role, context.Controller, hosts.OfType<Permanent>().ToArray(), context.Resolution);
            return hosts is [Permanent host] ? Attach(context, host) : ValueTask.CompletedTask;
        }

        internal ValueTask Attach(EffectContext context, Permanent host) =>
            TokenFactory.CreateRolesAsync(Role, context.Controller, [host], context.Resolution);

        // A price for a Role on a creature that has left buys nothing (CR 303.4i, 400.7).
        internal override RecipientChange? DescribePaymentBenefit() =>
            new(Host, Helps: Role != PredefinedToken.CursedRole, Temporary: false);

        internal override int? InstructionTargetValue(GameContext game, object candidate)
        {
            if (candidate is not Permanent creature || !creature.IsEffectivelyCreature()) return null;
            // A Role of the same player that waits on the stack arrives later and replaces this one (CR 303.7a, 704.5z).
            if (Players.Agents.RoleAndIncubatorPolicy.AwaitsARole(game, creature)) return 0;
            var mine = ReferenceEquals(creature.Controller, game.Self);
            var gain = Worth(Role.TokenName, creature);
            // The controller keeps one Role on a creature: the one already there goes (CR 704.5z).
            foreach (var old in creature.Attachments)
                if (ReferenceEquals(old.Controller, game.Self) && CurrentCharacteristics.HasSubtype(old, CardSubtype.Role))
                    gain -= CardNames.Has(old, Role.TokenName) ? gain : CardNames.Of(old).Sum(name => Worth(name, creature));
            return mine ? gain : -gain;
        }

        // What the Role of this name does for the creature it is on, in rough points. A keyword beside +1/+1 is worth more
        // on the larger creature.
        private static int Worth(string role, Permanent creature) => role switch
        {
            // CR 604.3, 613.4b: the base becomes 1/1, so it loses or gains what its own base is, a counted one too; counters
            // and pumps stay.
            "Cursed" => creature.OwnPowerAndToughness() is var (power, toughness) ? 2 - power - toughness : 0,
            // "... if its toughness is 3 or less".
            "Young Hero" => creature.GetEffectiveToughness() <= 3 ? 100 + creature.GetEffectivePower() : 1,
            "Monster" => (creature.HasEffectiveKeyword("Trample") ? 100 : 105) + creature.GetEffectivePower(),
            "Royal" => 105 + creature.GetEffectivePower(),
            "Wicked" or "Sorcerer" => 102 + creature.GetEffectivePower(),
            _ => 100 + creature.GetEffectivePower(),
        };

        internal override string? SourceIn(DefinitionSourceWriter writer) => Host.SourceIn(writer) is { } host
            ? writer.Using("Majik.Core.Tokens",
                $"new EffectDef.CreateRole(PredefinedToken.{Role.Name.Replace(" ", "", StringComparison.Ordinal)}, {host})")
            : null;
    }
}
