using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Return ... from your graveyard to your hand / the battlefield": the named cards still in a graveyard leave
    /// it at one time (CR 400.7, 603.2c, 603.6a). A target is read again as it resolves (CR 608.2b).</summary>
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
                    ReturnTo.LibraryTop => $"put {target.Description} on top of your library",
                    _ => $"return {target.Description} to the battlefield",
                }
                : null;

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
                // CR 401.7: 0 is the top.
                ReturnTo.LibraryTop => new ZoneMove(card, ZoneType.Library, owner) { LibraryIndex = 0 },
                _ => new ZoneMove(card, ZoneType.Hand, owner),
            });
        }

        if (moves is null) return ValueTask.CompletedTask;
        var zones = ResolvingGame.Zones(context.Resolution, null) ?? you.Game?.Services.Zones
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        return zones.MoveCardsToAsync(moves, context.Resolution);
    }
}
