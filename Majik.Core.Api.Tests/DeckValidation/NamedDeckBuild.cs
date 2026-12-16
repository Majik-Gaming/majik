using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.DeckValidation;

internal static class NamedDeckBuild
{
    // Some unproved flashback costs report a fault as the pool is built. Keep
    // those existing reports outside the test's execution context.
    internal static void Visit(IEnumerable<CardEntity> rows,
        Action<CardEntity, CardEntity, ICard, Player> visit, bool audit = true,
        ICardRepository? repository = null, GameOptions? options = null)
    {
        using var flow = ExecutionContext.SuppressFlow();
        Task.Run(() =>
        {
            var repo = repository ?? EmbeddedCardRepository.Shared;
            foreach (var chunk in rows.Chunk(2000))
            {
                using var observation = audit ? ConstructionAudit.Begin() : null;
                var table = new List<SeatSetup>
                {
                    new("deck check", chunk.Select(DeckCardShellBuilder.Build).ToList()),
                    new("opponent", Array.Empty<ICard>()),
                };
                using var facade = GameFacade.Create(new GameSetup(table, repo,
                    options ?? new GameOptions { UnprovedCardsArePlayable = false }));
                var seat = facade.Seats[0];
                var built = seat.Zones.GetZone(ZoneType.Library).GetCards().ToList();
                if (built.Count != chunk.Length)
                    throw new InvalidOperationException($"The pool check built {built.Count} cards for {chunk.Length} names.");
                for (var i = 0; i < chunk.Length; i++)
                {
                    var row = chunk[i];
                    visit(row, row.CanonicalRow ?? row, built[i], seat);
                }
            }
        }).GetAwaiter().GetResult();
    }
}
