using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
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
                : Who is Affected.YourGraveyardCards && To is ReturnTo.Battlefield
                    ? "return cards from your graveyard to the battlefield"
                    : null;

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder)
        {
            if (Who is not Affected.YourGraveyardCards || To is not ReturnTo.Battlefield) return null;
            var player = context.Controller;
            var value = 0;
            // At the offer the prospective payment is still on the battlefield, outside this selection.
            foreach (var pick in Who.Resolve(context))
                if (pick is Card card && !ZoneService.EntryIsProhibited(card, player))
                    value += GraveyardReturnPolicy.Value(this, card, player);
            return value;
        }

        internal override ValueTask Resolve(EffectContext context) => Return(context, Who.Resolve(context), To);
    }

    /// <summary>The one move of a graveyard return: every card in one call, so that what enters sees what enters with it
    /// (CR 603.6a). A card that left its graveyard, or is not a card, is left alone.</summary>
    private static ValueTask Return(EffectContext context, IReadOnlyList<object> picks, ReturnTo to)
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

        if (moves is null) return ValueTask.CompletedTask;
        var zones = ResolvingGame.Zones(context.Resolution, null) ?? you.Game?.Services.Zones
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        return moves.Count > 1 && to is ReturnTo.LibraryTop or ReturnTo.LibraryBottom
            ? zones.MoveInLibraryOrderAsync(moves, context.Resolution)
            : zones.MoveCardsToAsync(moves, context.Resolution);
    }
}
