using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The player or planeswalker the creature named by the attack firing is attacking (CR 506.4c, 508.7a). A battle is
    /// one only while it is also a planeswalker (CR 506.4e).</summary>
    public sealed record AttackedByIt : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override object? CombatForecastObject(Permanent? subject, object? side, Player? namedPlayer) =>
            side is Player || side is Permanent walker && CurrentCharacteristics.HasType(walker, CardType.Planeswalker) ? side : null;

        public bool SaysThatCreature { get; init; }

        internal override string SourceIn(DefinitionSourceWriter writer) => SaysThatCreature
            ? "new Affected.AttackedByIt { SaysThatCreature = true }" : "new Affected.AttackedByIt()";

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            if (context.Resolution.TriggeringAttack?.Attacker is not { } attacker) return [];

            // CR 506.4, 608.2h: combat retains the attack of a departed object, but has no attack for a creature
            // removed from combat while still present. A reselection replaces the attack's current defender (508.7a).
            var defender = CombatStatus.Of(context.Controller)?.DefenderOfRecordedAttack(attacker);
            return defender switch
            {
                Player { HasLost: false } player => [player],
                Permanent permanent when CurrentCharacteristics.HasType(permanent, CardType.Planeswalker) => [permanent],
                _ => [],
            };
        }
    }
}
