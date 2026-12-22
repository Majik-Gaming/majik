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
        public AddManaOfChosenColor(Seq<ManaColor> colors)
        {
            if (colors.Count < 2 || colors.Distinct().Count() != colors.Count)
                throw new ArgumentException("A choice of mana has at least two different colors.", nameof(colors));
            Colors = colors;
        }

        public Seq<ManaColor> Colors { get; }

        internal override BotIntent Intent => BotIntent.Ramp;

        internal override string SourceIn(DefinitionSourceWriter writer) => writer.Using("Majik.Core.ValueObjects",
            $"new EffectDef.AddManaOfChosenColor(Seq.Of({string.Join(", ", Colors.Select(c => $"ManaColor.{c}"))}))");

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var resolution = context.Resolution;
            var request = new ChoiceRequest(ChoiceKind.PickOne, "Choose a color of mana",
                Min: 1, Max: 1, Candidates: [.. Colors.Select(c => (object)c)], Intent: BotIntent.Ramp);
            var answer = await resolution.Decisions.Ask(
                DeclarativeChoice.Of(player, resolution.Game?.AsSeenBy(player), request), resolution.Ct)
                .ConfigureAwait(false);
            await player.AddManaToPoolAsync(ManaCost.OfType((ManaColor)answer[0], 1),
                resolution.ManaSource(context.SourceCard), ManaDuration.Step, resolution).ConfigureAwait(false);
        }
    }
}
