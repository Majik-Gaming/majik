using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData.Factories;
using Majik.Core.Players;
using Majik.Core.Game;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5196 — what a library-pick prompt carries in a real game: only the cards
/// the player may see (CR 401.2). A search shows the library searched (CR
/// 701.23a), also when it is another player's to decide (CR 724.1); looking at
/// cards shows those cards (CR 701.20e); a pick from the hand is no library pick.
/// </summary>
[WholeCards.OwnCardRows("Checks the private prompts and redacted moves seen by each seat and a spectator.")]
public class LibraryPickVisibilityInAGameTests
{
    private static string[] Of(int count, string name) => Enumerable.Repeat(name, count).ToArray();

    private sealed record Asked(PromptDto Prompt, Guid[] AliceLibrary, Guid[] BobLibrary);

    /// <summary>Alice casts <paramref name="spell"/>; every card-pick prompt of
    /// the game, with both libraries as they were then.</summary>
    private static async Task<List<Asked>> PlayAsync(LiveTable t, string spell, string? pick)
    {
        var asked = new List<Asked>();
        t.Observe = p =>
        {
            if (p.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)) || p.ChoiceView is not null)
                asked.Add(new Asked(p, Ids(t.Alice), Ids(t.Bob)));
        };
        if (pick is not null) t.PreferNames.Add(pick);
        await t.RunAsync(t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, spell))));
        t.Problems.Should().BeEmpty();
        return asked;
    }

    private static Guid[] Ids(Player p) => p.Zones.Library.GetCards().Select(c => c.InstanceId).ToArray();

    private static IEnumerable<Guid> Ids(IEnumerable<CardSnapshotDto>? cards) => cards!.Select(c => c.InstanceId);

    [Fact]
    public async Task LookingAtTheTopTwo_ShowsOnlyThose()
    {
        var t = LiveTable.Create(
            new Seat { Hand = ["Sea Gate Oracle"], Battlefield = Of(3, "Island") }, new Seat());

        var asked = (await PlayAsync(t, "Sea Gate Oracle", pick: null)).Should().ContainSingle().Subject;

        asked.Prompt.PlayerId.Should().Be(t.Alice.Id);
        Ids(asked.Prompt.LibraryView).Should().Equal(asked.AliceLibrary.Take(2));
        Ids(asked.Prompt.Candidates).Should().Equal(asked.AliceLibrary.Take(2));
        asked.Prompt.SearchedLibraryOf.Should().BeNull("nothing is searched");
    }

    [Fact]
    public async Task LookingForAnInstant_ShowsAllThreeLookedAt_AndOffersTheInstants()
    {
        var t = LiveTable.Create(
            new Seat { Hand = ["Augur of Bolas"], Battlefield = Of(2, "Island"), Library = Of(20, "Shock") },
            new Seat());

        // The pick, then the order of the two cards left ("on the bottom of your library in any order").
        var all = await PlayAsync(t, "Augur of Bolas", pick: null);
        all.Should().HaveCount(2);
        all[1].Prompt.ExpectedKinds.Should().NotContain(nameof(ChooseLibraryPickCommand));
        all[1].Prompt.Candidates.Should().HaveCount(2);
        var asked = all[0];

        Ids(asked.Prompt.LibraryView).Should().Equal(asked.AliceLibrary.Take(3));
        Ids(asked.Prompt.Candidates).Should().BeSubsetOf(asked.AliceLibrary.Take(3));
        asked.Prompt.Candidates!.Should().OnlyContain(c => c.Name == "Shock");
        asked.Prompt.SearchedLibraryOf.Should().BeNull();
    }

    [Theory]
    [InlineData(false, false, "Merfolk Looter")]
    [InlineData(true, false, "Forest")]
    [InlineData(true, false, "Merfolk Looter")]
    [InlineData(true, true, "Merfolk Looter")]
    public async Task KinshipShowsOnlyItsControllerTheLookAndLetsThemDeclineEitherChoice(
        bool look, bool reveal, string card)
    {
        const string source = "Ink Dissolver";
        const string lookQuestion = "Look at the top card of your library?";
        var t = LiveTable.Create(new Seat { Battlefield = [source], Library = Of(20, card), Wastes = 0 }, new Seat());
        t.YesNoAnswer = look;
        t.LibraryPickAnswer = prompt => new ChooseLibraryPickCommand(reveal ? prompt.Candidates?.Single().InstanceId : null);
        var publicReveals = new List<EventDto>();
        var privateLooks = new List<(EventDto Player, EventDto Opponent)>();
        using var sub = t.Facade.SubscribeEnvelopes(envelope =>
        {
            if (envelope.Public.Type != "CardRevealedEvent"
                || envelope.Public.Payload.GetProperty("reason").GetString() != source) return;
            if (envelope.PerPlayer is { } players) privateLooks.Add((players[t.Alice.Id], players[t.Bob.Id]));
            else publicReveals.Add(envelope.Public);
        });

        await t.RunAsync(_ => null);

        Assert.Empty(t.Problems);
        var first = Assert.Single(t.Prompts, prompt => prompt.YesNoView?.Question == lookQuestion);
        Assert.Equal(t.Alice.Id, first.PlayerId);
        Assert.Equal(source, first.YesNoView!.SourceCardName);
        Assert.Contains(nameof(ChooseYesNoCommand), first.ExpectedKinds);
        var choices = t.Prompts.Where(prompt => prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)));
        if (look && card == "Merfolk Looter")
        {
            var second = Assert.Single(choices);
            Assert.Equal(t.Alice.Id, second.PlayerId);
            Assert.Equal("Reveal Merfolk Looter from the top of your library?", second.Label);
            Assert.Equal(card, Assert.Single(second.LibraryView!).Name);
            Assert.Equal(Assert.Single(second.LibraryView!).InstanceId, Assert.Single(second.Candidates!).InstanceId);
            Assert.Equal(0, second.ChoiceView!.Min);
        }
        else Assert.Empty(choices);
        Assert.Equal(look ? 1 : 0, privateLooks.Count);
        foreach (var (player, opponent) in privateLooks)
        {
            Assert.Equal(card, player.Payload.GetProperty("cardName").GetString());
            Assert.Equal("(hidden)", opponent.Payload.GetProperty("cardName").GetString());
            Assert.Equal(Guid.Empty, opponent.Payload.GetProperty("cardId").GetGuid());
        }
        Assert.Equal(reveal ? 1 : 0, publicReveals.Count);
        Assert.All(publicReveals, shown => Assert.Equal(card, shown.Payload.GetProperty("cardName").GetString()));
        Assert.Equal(reveal ? 3 : 0, t.Bob.Zones.Graveyard.Count);
    }

    [Theory]
    [InlineData("Grim Tutor")]
    [InlineData("Demonic Tutor")]
    [InlineData("Diabolic Tutor")]
    [InlineData("Razaketh's Rite")]
    public async Task APrivateSearch_ShowsOnlyItsSearcherWhatItFound(string card)
    {
        var t = LiveTable.Create(
            new Seat { Hand = [card], Battlefield = Of(5, "Swamp") }, new Seat(), new Seat(), new Seat());
        var moves = new List<(EventDto Spectator, EventDto Searcher, EventDto[] Opponents)>();
        using var sub = t.Facade.SubscribeEnvelopes(envelope =>
        {
            if (envelope.Public.Type != "CardMovedEvent"
                || envelope.Public.Payload.GetProperty("from").GetString() != "Library"
                || envelope.Public.Payload.GetProperty("to").GetString() != "Hand"
                || envelope.Public.Payload.GetProperty("ownerId").GetGuid() != t.Alice.Id) return;
            if (envelope.PerPlayer is { } players)
                moves.Add((Assert.IsType<EventDto>(envelope.Spectator), players[t.Alice.Id],
                    t.Facade.Seats.Skip(1).Select(player => players[player.Id]).ToArray()));
        });

        var asked = Assert.Single(await PlayAsync(t, card, pick: null));

        Assert.DoesNotContain(t.Prompts, prompt => prompt.PlayerId != t.Alice.Id && prompt.LibraryView is not null);
        Assert.Equal(t.Alice.Id, asked.Prompt.PlayerId);
        Assert.True(asked.AliceLibrary.Length > 3);
        Assert.Equal(asked.AliceLibrary, Ids(asked.Prompt.LibraryView));
        Assert.Equal(asked.AliceLibrary, Ids(asked.Prompt.Candidates));
        Assert.Equal(t.Alice.Id, asked.Prompt.SearchedLibraryOf);
        Assert.Equal(1, asked.Prompt.ChoiceView!.Min);
        var move = Assert.Single(moves, move => move.Searcher.Payload.TryGetProperty("cardId", out var id)
            && asked.AliceLibrary.Contains(id.GetGuid()));
        foreach (var redacted in move.Opponents.Append(move.Spectator).Select(evt => evt.Payload))
        {
            Assert.True(redacted.GetProperty("hidden").GetBoolean());
            Assert.False(redacted.TryGetProperty("cardId", out _));
            Assert.False(redacted.TryGetProperty("cardName", out _));
        }
    }

    [Fact]
    public async Task ASearchByAControlledPlayer_ShowsTheControllerTheSearchedLibrary()
    {
        var t = LiveTable.Create(
            new Seat { Hand = ["Path to Exile"], Battlefield = Of(1, "Plains") },
            new Seat { Battlefield = ["Grizzly Bears"] });
        // CR 724.1 — Alice controls Bob.
        var control = t.Alice.Game!.Services.ControlPlayers;
        control.GrantControl(t.Alice, t.Bob);
        control.ConsumeControlFor(t.Bob, out _).Should().BeTrue();

        var asked = await PlayAsync(t, "Path to Exile", pick: null);

        var search = asked.Should().ContainSingle(a => a.Prompt.LibraryView != null).Subject;
        search.Prompt.PlayerId.Should().Be(t.Alice.Id, "she makes his choices");
        search.Prompt.SearchedLibraryOf.Should().Be(t.Bob.Id);
        Ids(search.Prompt.LibraryView).Should().Equal(search.BobLibrary);
        t.Prompts.Where(p => p.PlayerId == t.Bob.Id).Should().OnlyContain(p => p.LibraryView == null);
    }

    /// <summary>Tooth and Nail is refused in a game (#5293), so its
    /// second mode resolves here against a facade seat.</summary>
    [Fact]
    public async Task ToothAndNailsSecondMode_PicksFromTheHand_AndShowsNoLibrary()
    {
        var t = LiveTable.Create(new Seat { Hand = ["Grizzly Bears"] }, new Seat());
        var bears = t.In(t.Alice, ZoneType.Hand, "Grizzly Bears");
        var agent = t.Facade.RemoteAgentOf(t.Alice.Id);
        var prompts = new List<PromptDto>();
        using var sub = t.Facade.SubscribePrompts(prompts.Add);
        var effect = ToothAndNailFactory.BuildDefinition(t.Alice)
            .EffectFactory(new ChosenSpellParams(
                ModeIndex: ToothAndNailFactory.ModeReanimateFromHand, X: null, Targets: [], Mana: null!))
            .Single();

        var resolving = effect.ExecuteAsync(ResolutionContext.For(t.Alice, agent, null, null)).AsTask();

        var prompt = prompts.Should().ContainSingle().Subject;
        prompt.LibraryView.Should().BeNull();
        prompt.ExpectedKinds.Should().NotContain(nameof(ChooseLibraryPickCommand));
        Ids(prompt.Candidates).Should().Equal(bears.InstanceId);
        agent.Submit(new ChoiceCommand(prompt.ChoiceView!.Kind, [bears.InstanceId]) { PlayerId = t.Alice.Id });
        await resolving;
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }
}
