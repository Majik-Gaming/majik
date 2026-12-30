using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Keywords;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>How a line names the cards its own mill moved; every wording means the same cards (CR 701.17c).</summary>
    public enum MilledName
    {
        /// <summary>"From among them".</summary>
        Them,

        /// <summary>"From among the milled cards".</summary>
        TheMilledCards,

        /// <summary>"From among the cards milled this way".</summary>
        CardsMilledThisWay,
    }

    /// <summary>"Mill four cards. You may put a land card from among them into your hand" (CR 608.2c, 701.17). The pick is
    /// among the cards this mill moved to a public zone, wherever that is (CR 701.17c), and is the controller's choice as
    /// the instruction resolves (CR 608.2d). A shorter library gives what it has (CR 701.17b).</summary>
    public sealed record MillThenTake(int Count, CostSpellFilter What) : EffectDef
    {
        /// <summary>The printed name of the milled cards.</summary>
        public MilledName Called { get; init; }

        /// <summary>Printed as ", then you may put" in the mill's own sentence.</summary>
        public bool SameSentence { get; init; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) =>
            !probe.DrawsOnly && !player.HasLost && ReferenceEquals(probe.Controller, player) ? Count : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (CardKindPhrase.SourceIn(What, writer) is not { } what) return null;
            var printed = new List<string>();
            if (Called != MilledName.Them) printed.Add($"Called = EffectDef.MilledName.{Called}");
            if (SameSentence) printed.Add("SameSentence = true");
            var more = printed.Count == 0 ? "" : $" {{ {string.Join(", ", printed)} }}";
            return $"new EffectDef.MillThenTake({DefinitionLiterals.Number(Count)}, {what}){more}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            var rc = context.Resolution;
            var milled = await MillAction.ApplyAsync(player, Count, rc).ConfigureAwait(false);
            if (milled.Count == 0 || player.HasLost) return;

            var eligible = milled.Where(card => CardKindPhrase.Matches(What, card)).ToArray();
            var objects = eligible.Select(card => (card as Card)?.Ref).ToArray();
            var name = context.SourceName is { Length: > 0 } source ? source : "Mill";
            var pick = rc.DecisionsOf(player) is { } decisions
                ? await EffectQuestions.FromRevealedAsync(decisions, player, rc.Game, milled, eligible, optional: true,
                    $"{name}: put a card into your hand", rc.Ct).ConfigureAwait(false)
                : eligible.FirstOrDefault();

            // CR 400.7, 800.4a: only the object milled, and nothing for a player who has left.
            if (pick is null || player.HasLost) return;
            var at = Array.IndexOf(eligible, pick);
            if (at < 0 || (pick as Card)?.Ref != objects[at]) return;
            var move = new ZoneMove(pick, ZoneType.Hand);
            if (ZoneServiceRegistry.Get(player) is { } zones)
                await zones.MoveCardsToAsync([move], rc).ConfigureAwait(false);
            else
                ZoneService.MoveNonbattlefieldCards([pick], ZoneType.Hand);
        }
    }
}
