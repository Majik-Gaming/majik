using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Definitions;

public enum DamageWordOrder { PassiveTurnFirst, PassiveTurnLast, PassiveTurnBeforeSource, Active, ActiveThat, Exception }

public enum DamageEndWords { Usual, ThisCreature, It, ThatCreature, Sources, SourceAnd, SourceAndOr, CreatureAnd }

/// <summary>Where the sentence puts the source, recipient and duration. Resolution uses the damage match alone.</summary>
public readonly record struct DamageWording(DamageWordOrder Order, DamageEndWords From = default, DamageEndWords To = default);

public abstract partial record EffectDef
{
    /// <summary>CR 615.1, 615.6, 514.2. Prevent matching damage throughout this turn.
    /// Resolution binds named objects; group membership is checked when damage is dealt (CR 400.7, 611.2c).</summary>
    public sealed record PreventAllDamageThisTurn(DamageMatch Damage, DamageWording Wording = default) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Protection | BotIntent.CombatTrick;
        internal override bool HasInstructionValue => true;
        internal override bool IncludesTurnDamagePrevention() => true;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            TurnDamageWorth.For(game, this, source, null, givesUp);

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            TurnDamageWorth.For(game, this, null, candidate);

        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp) => InstructionValue(game, source, givesUp);

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets)
        {
            var renderer = Grammar.Engine.Start();
            renderer.UseTargets(targets);
            return DamageMatchPhrase.Print(Damage, Wording, renderer);
        }

        internal override string? SelfWords => Damage.From.Kind == DamageEndpointKind.Self ? SelfName(Wording.From)
            : Damage.To.Kind == DamageEndpointKind.Self ? SelfName(Wording.To) : null;

        private static string SelfName(DamageEndWords words) => words == DamageEndWords.It ? "it" : "this creature";

        internal int DeclaredTargets() => (Declares(Damage.From, Wording.From) ? 1 : 0)
            + (Declares(Damage.To, Wording.To) && !Damage.EitherEnd ? 1 : 0);

        internal override int? JoinedTargetSlot => Declares(Damage.From, Wording.From) ? Damage.From.Slot
            : Declares(Damage.To, Wording.To) ? Damage.To.Slot : null;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            DeclaredTargets() == 1 ? this with { Damage = Damage with
            {
                From = TakesSlot(Damage.From) ? Damage.From with { Slot = slot } : Damage.From,
                To = TakesSlot(Damage.To) ? Damage.To with { Slot = slot } : Damage.To,
            } } : null;

        private static bool Declares(DamageEndpoint endpoint, DamageEndWords form) =>
            TakesSlot(endpoint) && form is not (DamageEndWords.It or DamageEndWords.ThatCreature);

        internal static bool TakesSlot(DamageEndpoint endpoint) => endpoint.Kind is DamageEndpointKind.Target
            or DamageEndpointKind.FilteredExceptTarget or DamageEndpointKind.FilteredByTargetController;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var source = WriteEndpoint(Damage.From);
            var recipient = WriteEndpoint(Damage.To);
            return source is null || recipient is null ? null
                : writer.Using("Majik.Core.Targeting", writer.Using("Majik.Core.Cards.Types", writer.Using("Majik.Core.ValueObjects",
                    writer.Using("Majik.Core.Counters",
                        $"new EffectDef.PreventAllDamageThisTurn(new DamageMatch({source}, {recipient}, DamageKind.{Damage.Kind}, "
                        + $"{(Damage.EitherEnd ? "true" : "false")}), new DamageWording(DamageWordOrder.{Wording.Order}, "
                        + $"DamageEndWords.{Wording.From}, DamageEndWords.{Wording.To}))"))));

            string? WriteEndpoint(DamageEndpoint endpoint)
            {
                var filter = endpoint.Filter is null ? "null" : writer.Filter(endpoint.Filter) ?? TargetSpecSource.WriteFilter(endpoint.Filter);
                return filter is null ? null : $"new DamageEndpoint(DamageEndpointKind.{endpoint.Kind}, {filter}, {endpoint.Slot})";
            }
        }

        internal override Affected? PermanentForFollowingStep()
        {
            var endpoint = Damage.From.Kind == DamageEndpointKind.Any ? Damage.To
                : Damage.To.Kind == DamageEndpointKind.Any || Damage.EitherEnd ? Damage.From : null;
            return endpoint?.Kind switch
            {
                DamageEndpointKind.Target => new Affected.Target(endpoint.Slot),
                DamageEndpointKind.Self => new Affected.ThisObject(SelfWords),
                _ => null,
            };
        }

        internal override double ModeWorth(ModeJudge.View view) => view.TurnDamageShield(this);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var bus = ResolvingGame.Replacements(context.Resolution) ?? context.Controller.Game?.Services.Replacements;
            if (bus is null) return;
            DamageSourceChoice? chosen = null;
            if (Damage.From.Kind == DamageEndpointKind.ChosenSource)
            {
                chosen = await DamageSourceChoice.ChooseAsync(context.Resolution, context.Controller, bus, Damage.From.Filter, Damage)
                    .ConfigureAwait(false);
                if (chosen is null || !context.Controller.IsInGame) return;
            }
            var sources = Bind(Damage.From);
            var recipients = Damage.EitherEnd ? sources : Bind(Damage.To);
            if (sources is { Count: 0 } || recipients is { Count: 0 }) return;
            var self = context.Resolution.SourceObject ?? context.SourceCard?.Ref;
            var turn = ResolvingGame.Services(context.Resolution)?.TurnState ?? context.Controller.Game?.Services.TurnState;
            bus.Register(new TurnDamageShield(Damage,
                new(context.Controller, self, context.Source, sources, recipients, chosen), turn?.CombatPhasesThisTurn));

            ImmutableHashSet<DamageObject>? Bind(DamageEndpoint endpoint) =>
                TakesSlot(endpoint) ? context.Targets(endpoint.Slot).Select(DamageObjectOf).ToImmutableHashSet() : null;
        }

        internal static DamageObject DamageObjectOf(object target) => target switch
        {
            Card card => new(card.Ref, null),
            Spell spell when spell.Card is Card card => new(DamageSourceChoice.SpellObject(card, spell), null),
            Player player => new(null, player),
            _ => default,
        };
    }
}
