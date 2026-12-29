using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(DiscardCastFamily.FamilyName)]
public sealed class DiscardCastLineGames
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    internal static bool IsIndependentPrice(CardEntity card, PrintedLine line) =>
        Selects(card) && new DiscardCastFamily().Read(card, line) is not null;

    public static IPlaysLine LineGame => new CardLineGame(Play);

    public static TheoryData<string> Cards()
    {
        // ReleaseCardTheory applies the cohort selection after it reads the available rows.
        var filter = CardFilter.IsReleaseCheck ? CardFilter.Unfiltered : CardFilter.Current;
        return [.. new DiscardCastFamily().PlayedCards().Where(filter.Lists)];
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task CastForThePrintedDiscardPrice(string name) => Play(name, []);

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new DiscardCastFamily();
        if (lines.Count == 0) lines = family.LinesOf(name);
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            var frame = (Majik.Core.Definitions.DiscardCastDef)family.Define(line.Reading)!.Value.Single();
            var price = ManaCost.Parse(frame.Price.Cost);
            var madness = frame.Kind == Majik.Core.Definitions.DiscardCastKind.Madness;
            using var game = Table.New(deck: ScenarioKit.Library);
            var owner = game.Alice;
            var card = game.Place(owner, row.Name, ZoneType.Hand);
            game.Place(owner, "Grizzly Bears");
            var tapped = game.Place(game.Bob, "Craw Wurm");
            ((Majik.Core.Cards.Permanent)tapped).Tap();
            game.Place(game.Bob, "Grizzly Bears");
            game.Place(game.Bob, "Glorious Anthem");
            game.Place(owner, "Black Knight", ZoneType.Graveyard);
            game.Script(owner).OtherTargets = request =>
                request.LegalCandidates.Take(Math.Max(1, request.MinTargets)).ToArray();

            // A counterspell can be cast with madness while the spell it will counter is waiting.
            if (madness)
            {
                CounterSpellGame.Offer(game, owner, game.Bob, row.OracleText);
                game.Script(owner).QueueMode(0);
            }
            var casts = game.Record<SpellCastEvent>();
            if (!price.IsZero) game.AddMana(owner, FlashbackProof.Plain(frame.Price.Cost));

            Fx.DiscardCard(owner, card, wasCost: false);
            Assert.Equal(madness ? ZoneType.Exile : ZoneType.Graveyard, card.Zone);
            if (!madness)
            {
                var way = Assert.Single(CastOptions.Candidates(owner, game.Context(owner)),
                    option => option.Card == card && option.Alternative is MayhemAlternativeCost);
                Assert.Equal(price, way.ManaCost);
                Assert.True(await game.ActAsync(owner, new PriorityAction.CastSpell(card, [],
                    AlternativeCost: way.Alternative) { ZonePermissionId = way.ZonePermissionId, PricedPermission = true }));
                Assert.DoesNotContain(CastOptions.Candidates(owner, game.Context(owner)),
                    option => option.Card == card && option.Alternative is MayhemAlternativeCost);
            }

            await game.ResolveAsync();

            var played = Assert.Single(casts, entry => entry.Spell.Card == card);
            Assert.Equal(madness, played.FromExile);
            Assert.True(owner.ManaPool.IsEmpty);
        }
    }
}
