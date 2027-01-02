using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ObjectTokenBatchesInAGameTests
{
    [Theory]
    [InlineData(2, 2, false, 3)]
    [InlineData(4, 2, true, 6)]
    [InlineData(4, -2, false, 0)]
    public async Task CarrionCountsPowerWhenTheCreatureIsSacrificed(int seats, int boost, bool doubles, int expected)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        game.SetTurn(player);
        var creature = (Permanent)game.Place(player, "Llanowar Elves");
        game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(creature, boost, 0));
        if (doubles) await ScenarioKit.PutReplacement(game, player, "Parallel Lives");
        var spell = game.Place(player, "Carrion", ZoneType.Hand);
        Assert.NotNull(spell.Definition);
        var moves = game.Record<CardMovedEvent>();

        game.AddMana(player, "1BB");
        Assert.True(await game.CastAsync(player, spell), CardImplementation.RefusalOf(spell)?.Reason);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        Assert.Equal(expected, entries.Length);
        if (expected > 0) Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, move =>
        {
            var token = Assert.IsAssignableFrom<Permanent>(move.ArrivedCard);
            Assert.Equal("Insect Token", token.Name);
            Assert.Equal(0, token.GetEffectivePower());
            Assert.Equal(1, token.GetEffectiveToughness());
            Assert.Same(player, token.Controller);
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnIndestructibleArtifactStillSuppliesManaValue(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice);
        var artifact = game.Place(game.Players[^1], "Darksteel Ingot");
        var before = new TargetControllerSpellGame.Before(game);

        await ScenarioKit.Cast(game, game.Alice, "Artifact Mutation", "RG", artifact);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
        var owed = TargetControllerSpellGame.Owed("Destroy target artifact. Create X 1/1 green Saproling creature tokens, where X is that artifact's mana value");
        TargetControllerSpellGame.Paid(game, before, owed, game.Alice, 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnUncounterableCreatureSpellStillSuppliesManaValue(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.Place(game.Bob, "Gaea's Herald");
        var creature = await TargetSpellBatchGame.CastTarget(game, game.Bob, 3);
        var before = new TargetControllerSpellGame.Before(game);

        await ScenarioKit.Cast(game, game.Alice, "Spell Swindle", "3UU", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Contains(creature, before.NewFor(game.Bob));
        Assert.Equal(3, before.NewFor(game.Alice).Count(card => card is { IsToken: true, Name: "Treasure Token" }));
    }
}
