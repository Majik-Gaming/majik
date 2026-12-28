using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 201.5a, 701.14. The object that has the granted ability fights the object that granted it. Nothing
    /// happens if either has left the battlefield or is no longer a creature (CR 400.7, 701.14b).</summary>
    internal sealed record FightGranter : EffectDef, INamedFight
    {
        [DefinitionDerived("Every FightGranter has the same granter reference.")]
        private readonly Affected.Granter _granter = new();

        internal override BotIntent Intent => BotIntent.Removal;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.FightGranter()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Source is { } fighter && Fighters(context.Resolution, fighter) is { } pair)
                await Fx.FightTogetherAsync([pair], context.Resolution, recordFighters: false).ConfigureAwait(false);
        }

        public string Question => "Have this creature fight the creature that gave it this ability?";

        public bool OfferedBy(TriggeredAbilityDef frame) => frame.Targets.Count == 0;

        public Fx.FightPair? Fighters(ResolutionContext context, ICard source)
        {
            if (source is not Permanent fighter || !context.SourceIsStillThatPermanent(fighter)
                || _granter.Resolve(new EffectContext(context, source)) is not [Permanent granter]) return null;
            var pair = new Fx.FightPair(new(fighter), new(granter));
            return pair.First.Current is not null && pair.Second.Current is not null ? pair : null;
        }

        // CR 701.14, 704.5g. Yes to a fight that kills the granter, or that costs its controller nothing and damages it;
        // never against a granter of that player's own side. An estimate from the two creatures as they are: it does not
        // look for a prevention or a redirection.
        public BotIntent IntentFor(Fx.FightPair pair, Player controller)
        {
            var (first, second) = pair;
            Permanent mine = first.Current!, theirs = second.Current!;
            var owner = theirs.Controller ?? theirs.Owner!;
            var game = controller.Game;
            if (owner.Id == controller.Id || game?.AreOpponents(controller.Id, owner.Id) == false)
                return BotIntent.BenefitsOpponent;
            if (mine.GetEffectivePower() <= 0) return BotIntent.BenefitsOpponent;
            var kills = Players.Agents.FightPolicy.TakesLethalDamage(theirs, mine);
            var survives = !Players.Agents.FightPolicy.TakesLethalDamage(mine, theirs);
            return kills || survives ? BotIntent.Removal : BotIntent.BenefitsOpponent;
        }
    }
}
