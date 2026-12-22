using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>How the permission sentence of <see cref="EffectDef.ExileTopForPlay"/> is printed: "it"/"them" for "that
/// card"/"those cards", and the duration on the other side of its usual place. Rendering only: it never changes what
/// the instruction does.</summary>
internal readonly record struct ExileWording(bool Pronoun, bool DurationElsewhere);

public abstract partial record EffectDef
{
    /// <summary>Rules 406, 611.2a. Exile the top cards of your library and let you play them for the given duration.
    /// The number is read once, before anything moves (CR 608.2h), and one below zero is zero (CR 107.1b).</summary>
    public sealed record ExileTopForPlay(QuantityDef Count) : EffectDef
    {
        public ExileTopForPlay(int count) : this(new QuantityDef.Fixed(count)) { }

        public ExilePlayExpiry Expiry { get; init; } = ExilePlayExpiry.EndOfTurn;

        internal ExileWording Words { get; init; }

        internal bool SaysPlayIt
        {
            get => Words.Pronoun;
            init => Words = Words with { Pronoun = value };
        }

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var count = Count is QuantityDef.Fixed { Value: var n }
                ? n > 0 ? DefinitionLiterals.Number(n) : null
                : Count.SourceIn(writer);
            if (count is null) return null;
            var initializers = new List<string>();
            var expiry = Expiry switch
            {
                ExilePlayExpiry.EndOfTurn => null,
                ExilePlayExpiry.EndOfYourNextTurn => nameof(ExilePlayExpiry.EndOfYourNextTurn),
                ExilePlayExpiry.UntilYourNextEndStep => nameof(ExilePlayExpiry.UntilYourNextEndStep),
                _ => throw new InvalidOperationException($"No spelling for {Expiry}."),
            };
            if (expiry is not null) initializers.Add($"Expiry = ExilePlayExpiry.{expiry}");
            if (Words is { Pronoun: true, DurationElsewhere: false }) initializers.Add("SaysPlayIt = true");
            else if (Words != default)
                initializers.Add($"Words = new({Literal(Words.Pronoun)}, {Literal(Words.DurationElsewhere)})");
            var source = $"new EffectDef.ExileTopForPlay({count})";
            if (initializers.Count > 0) source += " { " + string.Join(", ", initializers) + " }";
            return expiry is null ? source : writer.Using("Majik.Core.Keywords", source);
        }

        private static string Literal(bool value) => value ? "true" : "false";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var controller = context.Controller;
            var resolution = context.Resolution;
            var zones = ResolvingGame.Zones(resolution, null) ?? controller.Game?.Services.Zones
                ?? throw new InvalidOperationException("Exile needs the resolving game's zones.");
            var count = Math.Max(0, Count.Evaluate(context));
            var cards = controller.Zones.Library.GetCards().Take(count).OfType<Card>().ToArray();
            await zones.MoveCardsToAsync(cards.Select(card => new Services.ZoneMove(card, ZoneType.Exile)).ToArray(),
                resolution).ConfigureAwait(false);
            foreach (var card in cards)
            {
                if (card.Zone != ZoneType.Exile) continue;
                ExilePlayPermission.GrantUntil(card, controller, PermittedCastPrice.ItsManaCost,
                    Expiry, ResolvingGame.EventBus(resolution, null));
            }
        }
    }
}
