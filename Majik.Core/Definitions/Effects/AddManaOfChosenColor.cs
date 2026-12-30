using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Mana;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Add {R} or {G}": one mana of one of the listed colors, chosen as the instruction is performed
    /// (CR 106.3, 106.4, 608.2d).</summary>
    public sealed record AddManaOfChosenColor : EffectDef
    {
        public AddManaOfChosenColor(Seq<ManaColor> colors, ManaDuration lasts = ManaDuration.Step)
        {
            if (colors.Count < 2 || colors.Distinct().Count() != colors.Count)
                throw new ArgumentException("A choice of mana has at least two different colors.", nameof(colors));
            Colors = colors;
            Lasts = lasts;
        }

        public Seq<ManaColor> Colors { get; }
        public ManaDuration Lasts { get; }

        internal override BotIntent Intent => BotIntent.Ramp;

        internal override IReadOnlyList<ManaCost>? ManaForThisStep(Players.Player caster, ICard spell,
            IReadOnlyList<Players.Player> players) =>
            Lasts == ManaDuration.Step ? [.. Colors.Select(color => ManaCost.OfType(color, 1))] : null;

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var duration = Lasts == ManaDuration.Step ? "" : writer.Using("Majik.Core.Mana", $", ManaDuration.{Lasts}");
            return writer.Using("Majik.Core.ValueObjects",
                $"new EffectDef.AddManaOfChosenColor(Seq.Of({string.Join(", ", Colors.Select(c => $"ManaColor.{c}"))}){duration})");
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            var resolution = context.Resolution;
            // With no seat the first candidate is the fallback. Keep the former green default for
            // "any color" without changing the order offered to a player (CR 105.4, 608.2d).
            var anyColorThisStep = Lasts == ManaDuration.Step && Colors.Count == 5;
            var options = anyColorThisStep && !resolution.Decisions.IsSeated(player)
                ? Colors.OrderByDescending(c => c == ManaColor.Green).Cast<object>().ToArray()
                : Colors.Cast<object>().ToArray();
            var label = anyColorThisStep && context.SourceName.Length > 0
                ? $"{context.SourceName}: mana color" : "Choose a color of mana";
            var request = new ChoiceRequest(ChoiceKind.PickOne, label,
                Min: 1, Max: 1, Candidates: options, Intent: BotIntent.Ramp)
                { ProducedManaDuration = Lasts };
            var answer = await resolution.Decisions.Ask(
                DeclarativeChoice.Of(player, resolution.Game?.AsSeenBy(player), request), resolution.Ct)
                .ConfigureAwait(false);
            // CR 800.4a: a controller who left while choosing adds no mana.
            if (player.HasLost || answer is not [ManaColor color]) return;
            await player.AddManaToPoolAsync(ManaCost.OfType(color, 1),
                resolution.ManaSource(context.SourceCard), Lasts, resolution).ConfigureAwait(false);
        }
    }
}
