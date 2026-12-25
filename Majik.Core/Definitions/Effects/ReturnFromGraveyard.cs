using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The named cards leave the graveyard together for a hand, the battlefield or a library (CR 400.7,
    /// 401.4, 603.2c, 603.6a). A target is checked again at resolution (CR 608.2b).</summary>
    public sealed record ReturnFromGraveyard(Affected Who, ReturnTo To) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent =>
            To is ReturnTo.Hand ? Cards.BotIntent.Draw : Cards.BotIntent.Buff;

        /// <summary>With no card to name the spell does nothing: the bot keeps it.</summary>
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: true, Temporary: false);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var to = To switch
            {
                ReturnTo.Battlefield { Tapped: true } => "new ReturnTo.Battlefield(Tapped: true)",
                ReturnTo.Battlefield => "new ReturnTo.Battlefield()",
                ReturnTo.LibraryBottom => "new ReturnTo.LibraryBottom()",
                ReturnTo.LibraryTop => "new ReturnTo.LibraryTop()",
                _ => "new ReturnTo.Hand()",
            };
            return $"new EffectDef.ReturnFromGraveyard({who}, {to})";
        }

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target]
                ? To switch
                {
                    ReturnTo.Hand => $"return {target.Description} to your hand",
                    ReturnTo.LibraryBottom => $"put {target.Description} on the bottom of your library",
                    ReturnTo.LibraryTop => $"put {target.Description} on top of your library",
                    _ => $"return {target.Description} to the battlefield",
                }
                : null;

        internal override ValueTask Resolve(EffectContext context) => Return(context, Who.Resolve(context), To);
    }

    /// <summary>The one move of a graveyard return: every card in one call, so that what enters sees what enters with it
    /// (CR 603.6a). A card that left its graveyard, or is not a card, is left alone.</summary>
    private static async ValueTask Return(EffectContext context, IReadOnlyList<object> picks, ReturnTo to)
    {
        var you = context.Controller;
        List<ZoneMove>? moves = null;
        foreach (var pick in picks)
        {
            if (pick is not ICard { Zone: ZoneType.Graveyard, Owner: { } owner } card) continue;
            (moves ??= new(picks.Count)).Add(to switch
            {
                ReturnTo.Battlefield battlefield => new ZoneMove(card, ZoneType.Battlefield, you, battlefield.Tapped),
                // CR 401.7: 0 is the top, the default is the bottom.
                ReturnTo.LibraryBottom => new ZoneMove(card, ZoneType.Library, owner),
                ReturnTo.LibraryTop => new ZoneMove(card, ZoneType.Library, owner) { LibraryIndex = 0 },
                _ => new ZoneMove(card, ZoneType.Hand, owner),
            });
        }

        if (moves is null) return;
        if (moves.Count > 1 && to is ReturnTo.LibraryTop or ReturnTo.LibraryBottom)
        {
            // CR 401.4: after rechecking targets, the owner orders the cards, highest first. These words
            // name only cards in your own graveyard (CR 400.3). Inserting each at index zero reverses them.
            var owner = moves[0].Card.Owner!;
            var resolution = context.Resolution;
            if (resolution.DecisionsOf(owner) is { } decisions && decisions.IsSeated(owner))
            {
                var end = to is ReturnTo.LibraryTop ? "top" : "bottom";
                var order = await decisions.Ask(new ChooseOrder<ICard>(owner,
                    new DecisionContext(DecisionReason.ReorderLibrary, $"Order the cards put on the {end} of your library")
                    {
                        View = resolution.Game,
                        Intent = BotIntent.LibraryReorder,
                    }, [.. moves.Select(move => move.Card)]), resolution.Ct).ConfigureAwait(false);
                for (var i = 0; i < moves.Count; i++) moves[i] = moves[i] with { Card = order[i] };
            }
            if (to is ReturnTo.LibraryTop) moves.Reverse();
        }
        var zones = ResolvingGame.Zones(context.Resolution, null) ?? you.Game?.Services.Zones
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        await zones.MoveCardsToAsync(moves, context.Resolution).ConfigureAwait(false);
    }
}
