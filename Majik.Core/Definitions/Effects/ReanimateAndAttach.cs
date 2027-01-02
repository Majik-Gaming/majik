using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The source changes what it enchants, returns the named creature card and attaches to it.
    /// This resolution creates the one-shot sacrifice (CR 303.4c, 400.7, 603.7a–e, 608.2c).</summary>
    public sealed record ReanimateAndAttach(bool Tapped = false, int? TargetSlot = null) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Buff;
        internal override ReturnFromGraveyard AsGraveyardReturn() =>
            new(new Affected.Target(TargetSlot ?? 0), new ReturnTo.Battlefield(Tapped: Tapped));

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ReanimateAndAttach({Tapped.ToString().ToLowerInvariant()}, {TargetSlot?.ToString() ?? "null"})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (context.Source is not { } aura || !resolution.SourceIsStillThatPermanent(aura)) return;
            var controller = context.Controller;
            var named = TargetSlot is { } slot ? context.Target(slot) : aura.Enchanted;
            if (named is not Permanent { Zone: ZoneType.Graveyard } creature || !controller.IsInGame) return;
            var zones = ResolvingGame.Zones(resolution, null);
            var triggers = ResolvingGame.Triggers(resolution, null);
            if (zones is null || triggers is null) return;

            if (TargetSlot is not null)
                aura.ActiveEffects!.Register(TypeEffects.AddSubtype(aura, CardSubtype.Aura));

            // The original enchant restriction is gone even if an entry prohibition stops the move.
            aura.LiveState.EnchantOnly = TrackedObject.Of(creature);
            var moves = await zones.MoveCardsReportingAsync(
                [new ZoneMove(creature, ZoneType.Battlefield, controller, Tapped) { ExpectedObject = creature.Ref }],
                resolution).ConfigureAwait(false);
            if (!resolution.SourceIsStillThatPermanent(aura)) return;

            var returned = moves is [{ To: ZoneType.Battlefield, Result: { } entrant }]
                && creature.Ref == entrant && creature.IsPresentOnBattlefield;
            if (returned)
            {
                aura.LiveState.EnchantOnly = TrackedObject.Of(creature);
                if (AuraEnchant.CanEnchant(aura, creature)) aura.AttachAura(creature);
            }

            // Even an illegal attachment leaves the watch in place before the next state-based actions.
            var operands = DelayedObjectOperands.Capture(resolution, aura,
                returned ? About.Objects(creature) : About.NoObject);
            var program = new TriggerProgram.SacrificeReanimatedCreatureWhenSourceLeaves();
            triggers.RegisterDelayed(program.Build(operands, controller, identity: null));
        }
    }
}
