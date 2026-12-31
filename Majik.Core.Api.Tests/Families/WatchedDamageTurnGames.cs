using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedDamageTurnGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Blaze Commando", 171, true)]
    [InlineData("Blaze Commando", 483, false)]
    public async Task BothBotsFinishAGameAfterTurningSpellDamageIntoTokens(string name, int seed, bool clientStarts)
    {
        var starting = new TestSeat(Deck: Enumerable.Repeat("Mountain", 6).ToArray());
        var opposing = new TestSeat(Deck: Enumerable.Repeat("Forest", 3).ToArray());
        using var game = new TestGame(starting, opposing, opposing, seed, dave: opposing, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == clientStarts
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        }

        game.Place(game.Alice, name);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.Place(game.Bob, "Farsight Mask");
        game.Place(game.Alice, "Mountain");
        game.SetTurn(game.Alice);
        var casts = game.Record<SpellCastEvent>();
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Contains(casts, cast => cast.Spell.Card == bolt);
        Assert.Contains(damage, hit => hit.SourceCard == bolt && hit.Amount == 3);
        Assert.Equal(2, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card is { IsToken: true, Name: "Soldier Token" }));

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 20).WaitAsync(HangGuard.Bound);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }

    [Theory]
    [InlineData(2, 289, true)]
    [InlineData(2, 907, false)]
    [InlineData(4, 641, true)]
    [InlineData(4, 811, false)]
    public async Task BothBotsWeighNoMercyWhenDecidingWhetherToAttack(int seats, int seed, bool client)
    {
        await Play(guarded: false);
        await Play(guarded: true);

        async Task Play(bool guarded)
        {
            var library = new TestSeat(Deck: Enumerable.Repeat("Forest", 9).ToArray());
            using var game = new TestGame(library, library, seats == 4 ? library : null, seed,
                dave: seats == 4 ? library : null, playersGame: true);
            game.SetAgent(game.Alice, client
                ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            var attacker = (Permanent)game.Place(game.Alice, "Ancient Brontodon");
            attacker.ClearSummoningSickness();
            if (guarded)
                foreach (var defender in game.Players.Skip(1)) game.Place(defender, "No Mercy");
            var attacks = game.Record<CreatureAttacksEvent>();

            await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);

            Assert.Equal(guarded ? 0 : 1, attacks.Count(hit => hit.Attacker == attacker));
            Assert.Equal(ZoneType.Battlefield, attacker.Zone);
        }
    }

    [Fact]
    public async Task TheDamagedPlayerCanConcedeWhileTheDrawChoiceWaits()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]),
            new Seat(), new Seat(Battlefield: ["Farsight Mask"]), new Seat());
        using var facade = table.Facade;
        var chooser = table.Carol;
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        table.PreferTargets.Add(chooser.Id);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.PlayerId != chooser.Id || prompt.YesNoView is null) return false;
            departure = facade.ConcedeAsync(chooser.Id);
            return true;
        };
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(bolt))).WaitAsync(HangGuard.Bound);

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(chooser.HasLost);
        Assert.Contains(hits, hit => hit.SourceCard == bolt && hit.TargetPlayer == chooser && hit.Amount == 3);
        Assert.Single(table.Prompts, prompt => prompt.PlayerId == chooser.Id && prompt.YesNoView is not null);
        Assert.DoesNotContain(facade.Log.Actions, action => action.Command is ChooseYesNoCommand { PlayerId: var seat } && seat == chooser.Id);
        Assert.Empty(table.Problems);
        Assert.Equal(0, facade.Game.Services.Decisions.FallbacksTaken);
    }
}
