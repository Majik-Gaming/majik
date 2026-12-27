using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.14, 400.7. The creature the trigger named fights the creature in its one target slot.</summary>
    internal sealed record FightTriggeringPermanent : EffectDef, INamedFight
    {
        internal override BotIntent Intent => BotIntent.Removal;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.FightTriggeringPermanent()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Fighters(context.Resolution) is { } pair)
                await Fx.FightTogetherAsync([pair], context.Resolution, recordFighters: false).ConfigureAwait(false);
        }

        public string Question => "Have the entering creature fight its target?";

        public bool OfferedBy(TriggeredAbilityDef frame) => frame is
        {
            When: TriggerDef.ObjectEnters { OneOrMore: false }, Targets: [var target],
        } && target == TargetSpec.CreaturePermanentYouDontControl;

        Fx.FightPair? INamedFight.Fighters(ResolutionContext context, ICard source) => Fighters(context);

        public BotIntent IntentFor(Fx.FightPair pair, Player controller) => BotIntent.Removal;

        internal static Fx.FightPair? Fighters(ResolutionContext context)
        {
            if (context.TriggeringObject is not { Card: Permanent entrant } named
                || context.ChosenTargets is not [[Permanent target]]) return null;
            var pair = new Fx.FightPair(new(entrant, named.Object), new(target));
            return pair.First.Current is not null && pair.Second.Current is not null ? pair : null;
        }
    }
}
