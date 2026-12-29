using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Abilities;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The destination within a card's owner's library (CR 400.3, 401.4, 401.7, 701.24c).</summary>
public sealed record LibraryPlace(LibraryPosition Position, QuantityDef? Depth = null) : IDefinitionData
{
    internal static LibraryPlace Top { get; } = new(LibraryPosition.Top);
    internal static LibraryPlace Bottom { get; } = new(LibraryPosition.Bottom);

    /// <summary>The two answers to "your choice of the top or bottom", in this order.</summary>
    internal static IReadOnlyList<string> Ends { get; } = ["Top of its owner's library", "Bottom of its owner's library"];

    internal int? Index(EffectContext context) => Position switch
    {
        LibraryPosition.Top => 0,
        LibraryPosition.Ordinal => Math.Max(1, Depth!.Evaluate(context)) - 1,
        LibraryPosition.Beneath => Math.Max(0, Depth!.Evaluate(context)),
        _ => null,
    };

    internal async ValueTask PutAsync(EffectContext context, IReadOnlyList<ICard> cards, Players.Player? departedOwner)
    {
        var resolution = context.Resolution;
        var index = Index(context);
        if (Position == LibraryPosition.ChooseEnd && cards.Count != 0)
        {
            if (context.Controller.HasLost) return;
            // An opponent's card on top is their next draw: the intents say so to a bot.
            var topHelps = cards.All(card => card.Owner == context.Controller);
            var end = await resolution.Decisions.ModeAsync(context.Controller, resolution.Game, Ends,
                [topHelps ? BotIntent.None : BotIntent.BenefitsOpponent, BotIntent.None], resolution.Ct).ConfigureAwait(false);
            if (end == 0) index = 0;
            if (context.Controller.HasLost) return;
        }

        if (cards.Count != 0)
        {
            var moves = cards.Select(card => new ZoneMove(card, ZoneType.Library) { LibraryIndex = index }).ToArray();
            var zones = ResolvingGame.Zones(resolution, null) ?? context.Controller.Game?.Services.Zones
                ?? Game.GameBuilder.BuildDetached().Services.Zones;
            if (moves.Length > 1 && Position != LibraryPosition.Shuffled)
                await zones.MoveInLibraryOrderAsync(moves, resolution).ConfigureAwait(false);
            else
                await zones.MoveCardsToAsync(moves, resolution).ConfigureAwait(false);
        }

        // The shuffle is still performed if a replacement moved the card elsewhere, or the named object is gone (CR 701.24c).
        if (Position != LibraryPosition.Shuffled) return;
        if (departedOwner is { HasLost: false }) LibraryShuffle.ShuffleLibrary(departedOwner, "put-into-library");
        else if (departedOwner is null)
            foreach (var owner in cards.Select(card => card.Owner).Distinct())
                if (owner is { HasLost: false }) LibraryShuffle.ShuffleLibrary(owner, "put-into-library");
    }

    internal string? SourceIn(CardText.DefinitionSourceWriter writer)
    {
        var depth = Depth?.SourceIn(writer);
        return Depth is not null && depth is null ? null
            : $"new LibraryPlace(LibraryPosition.{Position}" + (depth is null ? ")" : $", {depth})");
    }
}

public enum LibraryPosition
{
    Top,
    Bottom,
    Ordinal,
    Beneath,
    ChooseEnd,
    Shuffled,
}
