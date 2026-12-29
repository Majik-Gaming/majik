using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(TokenCreationReplacementFamily.FamilyName)]
[Trait("NotAGuard", "plays each token creation replacement")]
public sealed class TokenCreationReplacementInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TokenCreationReplacementFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame { get; } = new CardLineGame(Play);
    public static TheoryData<string> Cards() => Family.Cards();

    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.Define(reading) is [var frame]
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ReplacementChangesTheRightCreation(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var seating = Table.SeatAtLeast(seats);
            await Play(name, Family.LinesOf(name));
        }
    }

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        using var game = Table.New();
        var frame = Assert.IsType<TokenCreationReplacementDef>(Assert.Single(Family.Define(Assert.Single(lines).Reading)!));
        var owner = game.Alice;
        var card = game.Place(owner, name, ZoneType.Hand);
        game.AddMana(owner, FaceCast.PoolMana(card.ManaCost));
        Assert.True(await game.CastAsync(owner, card));
        await game.ResolveAsync();

        foreach (var player in game.Players)
        {
            var own = player == owner || frame.Wording == TokenCreationWording.AnyPlayer;
            await Create(game, player, "Raise the Alarm", "1W", "Soldier Token", 2, own &&
                frame.Kind is null && frame.Type != CardType.Artifact ? frame : null);
            await Create(game, player, "Strike It Rich", "R", "Treasure Token", 1, own &&
                (frame.Kind is null || frame.Kind == PredefinedToken.Treasure) && frame.Type != CardType.Creature ? frame : null);
        }

        if (frame.Wording != TokenCreationWording.AnyPlayer)
        {
            ((Card)card).ChangeController(game.Bob);
            await Create(game, owner, "Raise the Alarm", "1W", "Soldier Token", 2, null);
            await Create(game, game.Bob, "Strike It Rich", "R", "Treasure Token", 1,
                frame.Type == CardType.Creature || frame.Kind is not null && frame.Kind != PredefinedToken.Treasure ? null : frame);
        }

        game.Leave(card, ZoneType.Graveyard);
        await Create(game, owner, "Raise the Alarm", "1W", "Soldier Token", 2, null);
        await Create(game, owner, "Strike It Rich", "R", "Treasure Token", 1, null);
    }

    private static async Task Create(TestGame game, Player creator, string spellName, string cost,
        string tokenName, int originalCount, TokenCreationReplacementDef? replacement)
    {
        var spell = game.Place(creator, spellName, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(creator);
        game.AddMana(creator, cost);
        Assert.True(await game.CastAsync(creator, spell));
        await game.ResolveAsync();

        var expected = Enumerable.Repeat(tokenName, originalCount * (replacement?.Multiplier ?? 1)).ToList();
        var additional = replacement?.Extra switch
        {
            EffectDef.CreatePredefinedTokens predefined => predefined.Token.TokenName,
            EffectDef.CreateCreatureTokens creature => creature.TokenSpec().Name,
            _ => null,
        };
        if (additional is not null)
            expected.AddRange(Enumerable.Repeat(additional, replacement!.PerMatchingToken ? originalCount : 1));

        var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true })
            .ToArray();
        Assert.Equal(expected, arrivals.Select(move => move.ArrivedCard.Name));
        Assert.All(arrivals, move => Assert.Same(creator, move.ArrivedCard.Controller));
        if (expected.Count > 1)
        {
            Assert.NotNull(arrivals[0].Simultaneous);
            Assert.All(arrivals, move => Assert.Same(arrivals[0].Simultaneous, move.Simultaneous));
        }
    }
}
