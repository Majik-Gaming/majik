using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>Whether the colors are printed or chosen as the instruction resolves (CR 608.2d).</summary>
public enum ColorChangeChoice { Fixed, One, OneOrMore }

public abstract partial record EffectDef
{
    /// <summary>Changes the colors of the objects named as the instruction resolves (CR 105.3, 611.2c, 613.1e).</summary>
    public sealed record ChangeColors(Affected Who, Seq<ManaColor> Colors, ColorChangeChoice Choice,
        DurationDef Duration, bool InAddition = false) : EffectDef, IChangesAGroup, IPrintsDurationFirst
    {
        private static readonly ImmutableArray<ManaColor> Options =
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];
        private static readonly ImmutableArray<string> ColorNames = [.. Options.Select(color => color.ToString())];

        internal bool DurationFirst { get; init; }

        bool IPrintsDurationFirst.DurationFirst => DurationFirst;

        EffectDef IPrintsDurationFirst.Printing(bool durationFirst) => this with { DurationFirst = durationFirst };

        internal override int? ChangedTargetSlot => Who is Affected.Target target ? target.Slot : null;

        internal override EffectDef? OfEarlierTarget(int slot) =>
            Who is Affected.Target ? this with { Who = new Affected.Target(slot) } : null;

        internal override EffectDef ChangeAbout(Affected who) => this with { Who = who };

        internal override Affected? PermanentForFollowingStep() => Who;

        internal override string PermanentStepWords(string subject, bool continues) =>
            subject + " " + CardText.Families.ChangeColorsRow.Predicate(this)
            + (Duration == DurationDef.UntilEndOfTurn ? " until end of turn" : "");

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SelfWords => Who.SelfWords;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            Who.AskedAbout(targets) is { } recipient ? $"Change the color of {recipient}?" : null;

        internal override bool ActsOnNothing(ICard source, Game.GameContext game) =>
            Who is Affected.Each group && !group.PicksAny(game.Self, 0);

        internal override bool HasInstructionValue => true;

        internal override int? InstructionTargetValue(Game.GameContext game, object target) =>
            ColorChangeWorth.Best(game, this, [target]).Value;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Who is Affected.ThisObject && source is Permanent permanent && givesUp?.Invoke(permanent) != true
                ? ColorChangeWorth.Best(game, this, [source]).Value : 0;

        internal override void ProjectBoundStep(ref BoundStepWorth forecast) => forecast.Recolor(this);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who || writer.Duration(Duration) is not { } duration) return null;
            var colors = Colors.Count == 0 ? "default" : $"Seq.Of({string.Join(", ", Colors.Select(color => $"ManaColor.{color}"))})";
            writer.Namespaces.UnionWith(["Majik.Core.Layers", "Majik.Core.ValueObjects"]);
            return $"new EffectDef.ChangeColors({who}, {colors}, ColorChangeChoice.{Choice}, {duration}"
                + (InAddition ? ", InAddition: true" : "") + ")" + (DurationFirst ? " { DurationFirst = true }" : "");
        }

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (Choice != ColorChangeChoice.Fixed) return ChooseAndChange(context, group);
            Apply(group, Colors);
            return ValueTask.CompletedTask;
        }

        private async ValueTask ChooseAndChange(EffectContext context, IReadOnlyList<object> group)
        {
            var held = group.Where(IsPresent).Select(HeldTarget.Take).ToArray();
            if (held.Length == 0) return;
            var single = Choice == ColorChangeChoice.One;
            var question = context.Resolution.ForObject(new ColorChangeWorth.Offer(this, group, single)
            {
                View = context.Resolution.Game?.AsSeenBy(context.Controller),
            });
            IEnumerable<ManaColor> colors;
            if (single)
            {
                var color = await context.Resolution.Decisions.Ask(new ChooseOne<ManaColor>(context.Controller, question, Options),
                    context.Resolution.Ct).ConfigureAwait(false);
                if (!Options.Contains(color)) return;
                colors = [color];
            }
            else
            {
                var choices = await context.Resolution.Decisions.Ask(new ChooseOption(context.Controller, question, ColorNames, 1,
                    ColorNames.Length), context.Resolution.Ct).ConfigureAwait(false);
                if (choices is not { Count: > 0 }) return;
                colors = choices.Select(index => Options[index]);
            }
            Apply(held.Select(item => item.Current).OfType<object>().ToArray(), colors);
        }

        private bool IsPresent(object affected) => Affecting.Permanent(affected, Who) is not null
            || affected is Spell spell && spell.Controller.Game?.Services.Stack.OnStack().Contains(spell) == true;

        private void Apply(IReadOnlyList<object> group, IEnumerable<ManaColor> colors)
        {
            var part = ColorEffects.Change(colors, InAddition);
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
            {
                if (Affecting.Permanent(affected, Who) is { } target)
                    target.ActiveEffects!.Register(ColorEffects.BecomesColors(target, part, Duration));
                else if (affected is Spell spell && IsPresent(spell))
                    spell.SetColorState(SpellColorState.Apply(spell, part, Duration));
            }
        }
    }
}
