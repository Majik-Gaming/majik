using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[Objects] become [power]/[toughness] artifact creatures", with no duration: the type is
    /// added in layer 4 and the base power and toughness set in layer 7b (CR 613.1d, 613.4b), for as
    /// long as each stays the object it is (CR 400.7, 611.2a, 611.2c).</summary>
    public sealed record BecomeArtifactCreatures(Affected Who, int Power, int Toughness) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context).OfType<Permanent>().Where(permanent => permanent.ActiveEffects is not null).ToList();
            using var change = Affecting.ChangeTogether(group);
            foreach (var permanent in group)
            {
                var effects = permanent.ActiveEffects!;
                if (!CurrentCharacteristics.HasType(permanent, CardType.Artifact))
                    effects.Register(TypeEffects.AddType(permanent, CardType.Artifact), context.Resolution);
                effects.Register(TypeEffects.AddType(permanent, CardType.Creature), context.Resolution);
                effects.Register(PtEffects.AnimatedBasePt(permanent, Power, Toughness, untilEndOfTurn: false), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>"Sacrifice them at the beginning of the next end step": one delayed triggered ability for
    /// the objects named now (CR 603.7a, 603.7c). Its controller sacrifices those they still control
    /// (CR 701.21a).</summary>
    public sealed record SacrificeAtNextEndStep(Affected Who) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override ValueTask Resolve(EffectContext context)
        {
            var named = Who.Resolve(context).OfType<Card>().ToList();
            var you = context.Controller;
            if (named.Count == 0 || (ResolvingGame.Services(context.Resolution) ?? you.Game?.Services) is not { } services)
                return ValueTask.CompletedTask;
            var about = About.Objects(named);
            var source = (object?)context.Source ?? named[0];
            var now = Game.LogicalClockScope.Current.NextTimestamp();
            services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(source, you,
                new EventTriggerCondition<StepStartedEvent>((e, _) => e.StepType == StepStateType.End && e.Timestamp > now),
                about,
                effects: [new Effect("sacrifice them", async resolution =>
                {
                    var yours = about.StillThere.Where(card => ReferenceEquals(card.Controller, resolution.YouOf(you))).ToList<ICard>();
                    if (yours.Count > 0) await Fx.SacrificeAsync(yours, resolution).ConfigureAwait(false);
                })]));
            return ValueTask.CompletedTask;
        }
    }
}
