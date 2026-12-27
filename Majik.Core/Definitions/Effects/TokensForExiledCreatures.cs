using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile the chosen creatures together, then their last controllers each create one token per
    /// successful exile (CR 111.2, 608.2b, 608.2c, 608.2h, 701.13a).</summary>
    public sealed record TokensForExiledCreatures(Exile ExileStep, CreateCreatureTokens Token) : EffectDef
    {
        internal override BotIntent Intent => ExileStep.Intent;
        internal override TriggerOffer EventAmountNeeds => ExileStep.EventAmountNeeds | Token.EventAmountNeeds;
        public override RecipientChange? DescribeRecipientChange() => ExileStep.DescribeRecipientChange();

        // Exile and token creation change the battlefield. Any resulting triggers are separate instructions.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) => 0;
        public override bool TakesLife() => false;
        public override int LifeChange(LibraryTakeProbe probe, Player player) => 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            ExileStep.SourceIn(writer) is { } exile && Token.SourceIn(writer) is { } token
                ? $"new EffectDef.TokensForExiledCreatures({exile}, {token})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var moves = await Fx.ExileAndReportAsync(OnTheBattlefield(ExileStep.Who, context), context.Resolution)
                .ConfigureAwait(false);
            if (moves.Count == 0) return;

            // The report is keyed to the departing incarnation and captures its controller before all of the writes.
            // A later move (including the commander SBA, CR 903.9a) cannot change this result.
            var counts = new Dictionary<Player, int>();
            foreach (var move in moves)
                if (move is { From: ZoneType.Battlefield, To: ZoneType.Exile, WasCreature: true,
                    ControllerBeforeDeparture: { IsInGame: true } creator })
                    counts[creator] = counts.GetValueOrDefault(creator) + 1;

            if (counts.Count > 0)
                await TokenFactory.CreateForPlayersAsync(Token.TokenSpec(), counts, context.Resolution).ConfigureAwait(false);
        }
    }
}
