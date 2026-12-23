using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Graveyard return spells at whole tables: commanders, what stops a card entering, what a card is in a graveyard,
/// how it enters, four seats and what each sees, and forks taken while a choice is open.</summary>
public sealed class GraveyardReturnSpellTableTests
{
    private static Card Graveyard(TestGame game, string name) => game.Place(game.Alice, name, ZoneType.Graveyard);

    private static async Task<Card> Cast(TestGame game, string name, string mana, params Card[] targets)
    {
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets.Cast<object>().ToList());
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue($"{name} is cast");
        return spell;
    }

    private static async Task<IReadOnlyList<Card>> Offered(TestGame game, string name, string mana)
    {
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        IReadOnlyList<Card> offered = [];
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered = [.. request.LegalCandidates.OfType<Card>()];
            return [offered[0]];
        };
        await game.CastAsync(game.Alice, spell);
        return offered;
    }

    // CR 903.9b: a commander that would go from the graveyard to the hand may go to the command zone, its owner's choice.
    [Theory]
    [InlineData(true, ZoneType.Command)]
    [InlineData(false, ZoneType.Hand)]
    public async Task ACommanderReturnedToHand_MayGoToTheCommandZone(bool toCommand, ZoneType ends)
    {
        using var game = new TestGame(new(Commanders: ["Isamaru, Hound of Konda"]), new(Commanders: ["Isamaru, Hound of Konda"]),
            format: GameFormat.Commander);
        var commander = game.CommandersOf(game.Alice).Single();
        game.Place(game.Alice, commander, ZoneType.Graveyard);
        await Cast(game, "Raise Dead", "B", commander);
        game.Script(game.Alice).YesNoAsked.Clear();
        game.Script(game.Alice).QueueYesNo(toCommand);

        await game.ResolveAsync();

        commander.Zone.Should().Be(ends);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle().Which
            .Should().Be(CommandZoneReturn.QuestionInsteadOf(commander.Name, ZoneType.Hand));
    }

    // CR 903.9: nothing sends a commander entering the battlefield to the command zone, so nobody is asked.
    [Fact]
    public async Task ACommanderReturnedToTheBattlefield_JustEnters()
    {
        using var game = new TestGame(new(Commanders: ["Isamaru, Hound of Konda"]), new(Commanders: ["Isamaru, Hound of Konda"]),
            format: GameFormat.Commander);
        var commander = game.CommandersOf(game.Alice).Single();
        game.Place(game.Alice, commander, ZoneType.Graveyard);
        await Cast(game, "Zombify", "3B", commander);

        await game.ResolveAsync();

        commander.Zone.Should().Be(ZoneType.Battlefield);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
    }

    // CR 614.17, 614.6: what stops, or replaces, a card entering from a graveyard.
    [Theory]
    [InlineData("Grafdigger's Cage", "Helping Hand", "W", "Grizzly Bears", ZoneType.Graveyard)]
    [InlineData("Grafdigger's Cage", "Raise Dead", "B", "Grizzly Bears", ZoneType.Hand)]
    [InlineData("Containment Priest", "Helping Hand", "W", "Grizzly Bears", ZoneType.Exile)]
    [InlineData("Containment Priest", "Zombify", "3B", "Grizzly Bears", ZoneType.Exile)]
    [InlineData("Containment Priest", "Refurbish", "3W", "Mind Stone", ZoneType.Battlefield)]
    public async Task WhatStopsACardEntering_IsObeyed(string stopper, string name, string mana, string card, ZoneType ends)
    {
        using var game = new TestGame(carol: new());
        game.Enter(game.Bob, stopper);
        var target = Graveyard(game, card);
        var spell = await Cast(game, name, mana, target);

        await game.ResolveAsync();

        target.Zone.Should().Be(ends);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 709.4, 712.8a, 715.4, 702.73a: in a graveyard a split card is both halves, a double-faced card its front, an
    // Adventurer card only its creature, and a changeling every creature type.
    [Theory]
    [InlineData("Call to Mind", "2U", new[] { "Fire // Ice", "Shatterskull Smashing" }, new[] { "Bonecrusher Giant", "Delver of Secrets" })]
    [InlineData("Déjà Vu", "2U", new[] { "Shatterskull Smashing" }, new[] { "Bonecrusher Giant", "Fire // Ice" })]
    [InlineData("Nature's Spiral", "1G", new[] { "Bonecrusher Giant", "Delver of Secrets" }, new[] { "Fire // Ice", "Shatterskull Smashing" })]
    [InlineData("Disentomb", "B", new[] { "Bonecrusher Giant", "Delver of Secrets", "Dryad Arbor" }, new[] { "Fire // Ice", "Shatterskull Smashing" })]
    [InlineData("Reborn Hope", "GW", new[] { "Fire // Ice", "Wear // Tear" }, new[] { "Bonecrusher Giant", "Ornithopter" })]
    [InlineData("Helping Hand", "W", new[] { "Bonecrusher Giant", "Delver of Secrets", "Dryad Arbor" }, new[] { "Serra Angel" })]
    [InlineData("Boggart Birth Rite", "B", new[] { "Woodland Changeling", "Goblin Guide", "Boggart Birth Rite" }, new[] { "Grizzly Bears" })]
    [InlineData("Revive", "1G", new[] { "Dryad Arbor", "Watchwolf" }, new[] { "Forest", "Ornithopter" })]
    public async Task WhatACardIsInTheGraveyard_DecidesTheOffer(string name, string mana, string[] yes, string[] no)
    {
        using var game = new TestGame();
        var named = yes.Select(card => Graveyard(game, card)).ToList();
        foreach (var card in no) Graveyard(game, card);

        (await Offered(game, name, mana)).Should().BeEquivalentTo(named);
    }

    // CR 712.8a, 712.14a: it enters with its front face up; an Adventurer card enters as its creature.
    [Theory]
    [InlineData("Delver of Secrets", "Delver of Secrets")]
    [InlineData("Bonecrusher Giant", "Bonecrusher Giant")]
    public async Task ACardWithTwoFaces_EntersAsItsFront(string card, string name)
    {
        using var game = new TestGame();
        var target = (Permanent)Graveyard(game, card);
        await Cast(game, "Helping Hand", "W", target);

        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Battlefield);
        target.Name.Should().Be(name);
        target.IsTapped.Should().BeTrue();
    }

    // CR 614.12, 614.13, 707.9: what is chosen as a card enters is chosen by the player it enters under, and only then.
    [Theory]
    [InlineData("Helping Hand", "W", "Phantasmal Image", true)]
    [InlineData("Zombify", "3B", "Clone", false)]
    public async Task ACopierReturned_EntersAsACopy(string name, string mana, string copier, bool tapped)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Serra Angel");
        var target = (Permanent)Graveyard(game, copier);
        await Cast(game, name, mana, target);
        game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Battlefield, "it entered as a 4/4, not as a 0/0");
        target.GetEffectivePower().Should().Be(4);
        target.IsTapped.Should().Be(tapped);
    }

    // CR 614.1c, 122.6: counters it enters with, tapped or not; X is 0 for a card that was not cast (CR 107.3m).
    [Theory]
    [InlineData("Helping Hand", "W", "Arcbound Worker", 1, ZoneType.Battlefield)]
    [InlineData("Zombify", "3B", "Arcbound Worker", 1, ZoneType.Battlefield)]
    [InlineData("Refurbish", "3W", "Arcbound Worker", 1, ZoneType.Battlefield)]
    [InlineData("Helping Hand", "W", "Walking Ballista", 0, ZoneType.Graveyard)]
    public async Task ACardThatEntersWithCounters_HasThem(string name, string mana, string card, int power, ZoneType ends)
    {
        using var game = new TestGame();
        var target = (Permanent)Graveyard(game, card);
        await Cast(game, name, mana, target);

        await game.ResolveAsync();
        game.CheckStateBasedActions();

        target.Zone.Should().Be(ends);
        if (ends == ZoneType.Battlefield) target.GetEffectivePower().Should().Be(power);
    }

    // CR 603.6a, 603.10: enters triggers of the returned cards and of what watches; the leave trigger sees one event.
    [Fact]
    public async Task ThreeHeroesEnterTogether_AndEachWatcherSeesThemAll()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Soul Warden");
        game.Place(game.Alice, "Insidious Roots");
        Card[] heroes = [Graveyard(game, "Ant-Man, Scott Lang"), Graveyard(game, "Woodland Changeling"), Graveyard(game, "Changeling Outcast")];
        var life = game.Alice.LifeTotal;
        await Cast(game, "Wondrous Revival", "4WW", heroes);

        await game.ResolveAsync();

        heroes.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        var plants = game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name.Contains("Plant"));
        plants.Should().Be(1, "the cards left the graveyard at one time (CR 603.2c)");
        game.Alice.LifeTotal.Should().Be(life + 4, "three creatures and the Plant");
    }

    // CR 111.7, 110.5g: a token that dies is no card and is gone before anything can target it.
    [Fact]
    public async Task ADeadToken_IsNeverOffered()
    {
        using var game = new TestGame();
        await Cast(game, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().ToList();
        tokens.Should().HaveCount(2);
        foreach (var token in tokens) game.Leave(token, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        var bears = Graveyard(game, "Grizzly Bears");

        (await Offered(game, "Raise Dead", "B")).Should().Equal(bears);
    }

    // A spell with a needed target and nothing to name can't be cast (CR 601.2c); every card of "up to" can be.
    [Theory]
    [InlineData("Raise Dead", "B", false)]
    [InlineData("Regrowth", "1G", false)]
    [InlineData("Dutiful Return", "3B", true)]
    public async Task WithNothingToReturn(string name, string mana, bool castable)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        if (castable) game.Script(game.Alice).QueueTargets([]);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, []))).Should().Be(castable);
        await game.ResolveAsync();
        spell.Zone.Should().Be(castable ? ZoneType.Graveyard : ZoneType.Hand);
    }

    // CR 400.2, 601.2c: four seats. The target was public, so every seat is told which card went to the hand; the rest of
    // the hand stays hidden from the others.
    [Theory]
    [InlineData("Raise Dead", "Swamp", 1, ZoneType.Hand)]
    [InlineData("Zombify", "Swamp", 4, ZoneType.Battlefield)]
    public async Task FourSeats_SeeTheReturnedCard_AndNothingElseOfTheHand(string name, string land, int lands, ZoneType ends)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [name, "Shivan Dragon"], Battlefield: [.. Enumerable.Repeat(land, lands)], Graveyard: ["Grizzly Bears", "Hill Giant"]),
            new Seat(Graveyard: ["Serra Angel"]), new Seat(Graveyard: ["Serra Angel"]), new Seat(Graveyard: ["Serra Angel"]));
        var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, name);
        var bears = table.In(table.Alice, ZoneType.Graveyard, "Grizzly Bears");
        table.PreferTargets.Add(bears.InstanceId);
        var sent = new List<string>();
        using var events = facade.SubscribeEnvelopes(e =>
        {
            lock (sent)
                if (table.AliceTurn)
                    sent.AddRange(facade.Seats.Skip(1).Select(seat => e.PerPlayer?.GetValueOrDefault(seat.Id) ?? e.Public)
                        .Append(e.Spectator ?? e.Public).Select(view => JsonSerializer.Serialize(view)));
        });
        var cast = false;
        string[]? views = null;
        ZoneType? after = null;

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || table.StackCount > 0) return null;
            if (cast)
            {
                if (after is null)
                {
                    after = bears.Zone;
                    views = [.. facade.Seats.Skip(1).Select(seat => JsonSerializer.Serialize(facade.GetStateFor(seat.Id)))];
                }

                return null;
            }

            cast = true;
            return LiveTable.Cast(spell);
        });

        table.Problems.Should().BeEmpty();
        after.Should().Be(ends);
        lock (sent)
        {
            sent.Should().Contain(view => view.Contains("Grizzly Bears", StringComparison.Ordinal));
            sent.Should().NotContain(view => view.Contains("Shivan Dragon", StringComparison.Ordinal));
        }

        views.Should().HaveCount(3).And.NotContain(view => view.Contains("Shivan Dragon", StringComparison.Ordinal));
        var offer = table.Prompts.First(p => p.Candidates is { Count: > 0 } && p.PlayerId == table.Alice.Id
            && p.Candidates.Any(c => c.InstanceId == bears.InstanceId));
        offer.Candidates!.Select(c => c.Name).Should().BeEquivalentTo("Grizzly Bears", "Hill Giant");
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game, string? target = null) => SandboxGame.From(game.Players, new GameRandom(1),
        _ => new ScriptedAgent
        {
            PlainAnswers = true, OtherTargets = request => [request.LegalCandidates.OfType<Card>().Single(card => card.Name == target)],
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

    // A fork, and a fork of it, taken before the spell is cast: each branch casts it and chooses its own card.
    [Theory]
    [InlineData("Raise Dead", "B", ZoneType.Hand)]
    [InlineData("Helping Hand", "W", ZoneType.Battlefield)]
    [InlineData("Regrowth", "1G", ZoneType.Hand)]
    public async Task ForkedBeforeTheChoice_EachBranchChoosesItsOwnCard(string name, string mana, ZoneType ends)
    {
        using var live = new TestGame(carol: new());
        live.SetTurn(live.Alice);
        var bears = Graveyard(live, "Grizzly Bears");
        var elves = Graveyard(live, "Llanowar Elves");
        var spell = live.Place(live.Alice, name, ZoneType.Hand);
        live.AddMana(live.Alice, mana);
        var fork = Fork(live.Game, elves.Name);
        SandboxGame[] branches = [Fork(fork.Game, elves.Name), fork];
        (await live.CastAsync(live.Alice, spell, bears)).Should().BeTrue();
        await live.ResolveAsync();
        var settled = Fingerprint(live.Game);

        foreach (var branch in branches)
        {
            var own = branch.State.CardMap[elves.InstanceId];
            using (branch.Driver.Open())
            {
                (await branch.Driver.ActAsync(branch.Game.Players[0],
                    new PriorityAction.CastSpell(branch.State.CardMap[spell.InstanceId], []))).Should().BeTrue();
                await branch.Driver.PriorityRoundAsync();
            }

            own.Zone.Should().Be(ends);
            branch.State.CardMap[bears.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            Fingerprint(live.Game).Should().Be(settled, "a branch changes only itself");
        }

        bears.Zone.Should().Be(ends);
        elves.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 303.4f: the returned Aura's host is chosen as the spell resolves. Each branch answers that choice for itself, also
    // when it is played while the live game waits for its own answer.
    [Fact]
    public async Task ForkedBeforeTheAurasHostIsChosen_EachBranchAnswersForItself()
    {
        using var live = new TestGame(carol: new());
        var bears = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        var giant = (Permanent)live.Place(live.Carol, "Hill Giant");
        var aura = (Permanent)Graveyard(live, "Pacifism");
        await Cast(live, "Obzedat's Aid", "3WB", aura);
        var fork = Fork(live.Game);
        SandboxGame[] branches = [Fork(fork.Game), fork];
        var asked = 0;
        live.Script(live.Alice).QueueFromPile(hosts =>
        {
            asked++;
            hosts.Should().BeEquivalentTo(new[] { bears, giant });
            aura.Zone.Should().Be(ZoneType.Graveyard, "the choice comes before the move (CR 614.12)");
            foreach (var branch in branches)
            {
                branch.State.StackCopyIssues.Should().BeEmpty();
                using (branch.Driver.Open()) branch.Driver.PriorityRoundAsync().GetAwaiter().GetResult();
                var own = (Permanent)branch.State.CardMap[aura.InstanceId];
                own.Zone.Should().Be(ZoneType.Battlefield);
                own.AttachedTo.Should().BeSameAs(branch.State.CardMap[bears.InstanceId]);
            }

            aura.Zone.Should().Be(ZoneType.Graveyard, "a branch changes only itself");
            return giant;
        });

        await live.ResolveAsync();

        asked.Should().Be(1);
        aura.AttachedTo.Should().BeSameAs(giant);
        Fingerprint(branches[0].Game).Should().Be(Fingerprint(branches[1].Game));
    }
}
