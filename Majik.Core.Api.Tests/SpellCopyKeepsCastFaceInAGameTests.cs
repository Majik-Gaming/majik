using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 707.10, 707.2, 608.2h: a copy of a spell cast as one of a card's faces has that face's characteristics
/// from the start, whatever becomes of the card (CR 716.3b, 709.3, 712.6).
/// </summary>
[OwnCardRows("Casts and copies spells across different face layouts after the original leaves the stack.")]
public sealed class SpellCopyKeepsCastFaceInAGameTests
{
    private const string Frolic = "Brightcap Badger // Fungus Frolic";
    private const string Flush = "Stormshriek Feral // Flush Out";

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Island", "Mountain", "Swamp", "Plains", "Forest", "Island", "Mountain"]);
        var more = seats > 2 ? seat : null;
        return new(seat, seat, more, dave: more);
    }

    private static Player Last(TestGame game) => game.Context().AllPlayers[^1];

    private static Spell Top(TestGame game) => game.Services.Stack.Top.Should().BeOfType<Spell>().Subject;

    private static Card Give(TestGame game, Player player, string name, ZoneType zone = ZoneType.Hand) =>
        game.Place(player, name, zone);

    /// <summary>The card cast by the option whose label holds <paramref name="label"/>.</summary>
    private static async Task<Spell> CastAs(TestGame game, Card card, string label, string mana, params object[] targets)
    {
        game.AddMana(game.Alice, mana);
        CastOption option;
        using (game.Game.EnterScope())
        {
            var options = CastOptions.Candidates(game.Alice, game.Context(game.Alice)).Where(o => o.Card == card).ToArray();
            option = options.Should().ContainSingle(o => label == "fuse" ? o.Kind == CastOptions.FuseKind : o.Label.Contains(label) && o.Kind != CastOptions.FuseKind,
                "the options are {0}", string.Join(", ", options.Select(o => o.Label))).Subject;
        }
        foreach (var target in targets) game.Script(game.Alice).QueueTargets([target]);
        var reversed = game.Record<CastReversedEvent>();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative,
            MdfcBackFace: option.BackFace)))
            .Should().BeTrue("{0} is cast: {1}", label, string.Join("; ", reversed.Select(r => r.Reason)));
        return Top(game);
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }

    /// <summary>The abilities above the top spell resolve, as triggers of a cast or a copy do.</summary>
    private static async Task ResolveAbilities(TestGame game)
    {
        while (game.Services.Stack.Top is not (Spell or null)) await ResolveTop(game);
    }

    /// <summary>Flare of Duplication on <paramref name="target"/> resolves; the copy is on top. Targets are kept.</summary>
    private static async Task<Spell> Flare(TestGame game, Spell target, params object[] targets)
    {
        var flare = Give(game, game.Alice, "Flare of Duplication");
        game.AddMana(game.Alice, "1RR");
        game.Script(game.Alice).QueueTargets([target]);
        foreach (var kept in targets) game.Script(game.Alice).QueueTargets([kept]);
        (await game.CastAsync(game.Alice, flare)).Should().BeTrue("the copy is a legal target (CR 707.10)");
        await ResolveAbilities(game);
        await ResolveTop(game);
        var copy = game.Services.Stack.GetAll().OfType<Spell>().Last();
        copy.IsCopy.Should().BeTrue();
        return copy;
    }

    /// <summary>The last seat counters <paramref name="spell"/> (CR 701.6a), or returns or exiles it.</summary>
    private static async Task Remove(TestGame game, Spell spell, string with)
    {
        var card = Give(game, Last(game), with);
        game.AddMana(Last(game), "1UU");
        (await game.CastAsync(Last(game), card, spell)).Should().BeTrue($"{with} is cast");
        await ResolveAbilities(game);
        await ResolveTop(game);
    }

    private static void IsSpellOf(Spell copy, string name, CardType type)
    {
        copy.Card.Name.Should().Be(name);
        CurrentCharacteristics.Types(copy.Card).Should().Equal(type);
    }

    [Theory]
    [InlineData(Frolic, "Fungus Frolic", "2G", 2, "Counterspell", ZoneType.Graveyard)]
    [InlineData(Frolic, "Fungus Frolic", "2G", 4, "Counterspell", ZoneType.Graveyard)]
    [InlineData(Frolic, "Fungus Frolic", "2G", 2, "Remand", ZoneType.Hand)]
    [InlineData(Frolic, "Fungus Frolic", "2G", 4, "Dissipate", ZoneType.Exile)]
    [InlineData(Flush, "Flush Out", "1R", 2, "Counterspell", ZoneType.Graveyard)]
    [InlineData(Flush, "Flush Out", "1R", 4, "Counterspell", ZoneType.Graveyard)]
    [InlineData(Flush, "Flush Out", "1R", 4, "Remand", ZoneType.Hand)]
    [InlineData(Flush, "Flush Out", "1R", 2, "Dissipate", ZoneType.Exile)]
    public async Task TheCopyAndItsCopyStayTheSpellCast_AfterTheOriginalLeaves(
        string name, string face, string mana, int seats, string removal, ZoneType to)
    {
        using var game = NewGame(seats);
        var card = Give(game, game.Alice, name);
        var type = name == Frolic ? CardType.Instant : CardType.Sorcery;
        var original = await CastAs(game, card, face, mana);
        var copy = await Flare(game, original);

        await Remove(game, original, removal);

        card.Zone.Should().Be(to);
        IsSpellOf(copy, face, type);
        var second = await Flare(game, copy);
        IsSpellOf(second, face, type);
        // Each copy of Flush Out discards a card: not the one it was cast from.
        if (name == Flush)
            for (var copies = 0; copies < 2; copies++)
                game.Script(game.Alice).QueueFromHand(Give(game, game.Alice, "Opt"));
        await game.ResolveAsync();
        card.Zone.Should().Be(to, "a copy moves no card (CR 707.10a)");
    }

    [Theory]
    [InlineData("Fire // Ice", "Cast Fire", "1R", 2, "Fire", "Counterspell", ZoneType.Graveyard)]
    [InlineData("Fire // Ice", "Cast Fire", "1R", 4, "Fire", "Remand", ZoneType.Hand)]
    [InlineData("Fire // Ice", "Cast Ice", "1U", 4, "Ice", "Counterspell", ZoneType.Graveyard)]
    [InlineData("Fire // Ice", "Cast Ice", "1U", 2, "Ice", "Dissipate", ZoneType.Exile)]
    [InlineData("Wear // Tear", "Cast Wear", "1R", 2, "Wear", "Remand", ZoneType.Hand)]
    [InlineData("Wear // Tear", "Cast Tear", "W", 4, "Tear", "Dissipate", ZoneType.Exile)]
    [InlineData("Wear // Tear", "fuse", "1RW", 2, "Wear // Tear", "Counterspell", ZoneType.Graveyard)]
    [InlineData("Wear // Tear", "fuse", "1RW", 4, "Wear // Tear", "Remand", ZoneType.Hand)]
    [InlineData("Wear // Tear", "fuse", "1RW", 2, "Wear // Tear", "Dissipate", ZoneType.Exile)]
    [InlineData("Spikefield Hazard // Spikefield Cave", "Cast Spikefield Hazard", "R", 4, "Spikefield Hazard", "Counterspell", ZoneType.Graveyard)]
    [InlineData("Spikefield Hazard // Spikefield Cave", "Cast Spikefield Hazard", "R", 2, "Spikefield Hazard", "Remand", ZoneType.Hand)]
    public async Task ASplitFusedOrModalCopyKeepsItsFace(
        string name, string label, string mana, int seats, string face, string removal, ZoneType to)
    {
        using var game = NewGame(seats);
        var bob = game.Bob;
        object[] targets = label switch
        {
            "Cast Fire" or "Cast Spikefield Hazard" => [bob],
            "Cast Ice" => [Give(game, bob, "Grizzly Bears", ZoneType.Battlefield)],
            "Cast Wear" => [Give(game, bob, "Sol Ring", ZoneType.Battlefield)],
            "Cast Tear" => [Give(game, bob, "Glorious Anthem", ZoneType.Battlefield)],
            "fuse" => [Give(game, bob, "Sol Ring", ZoneType.Battlefield), Give(game, bob, "Glorious Anthem", ZoneType.Battlefield)],
            _ => [],
        };
        var card = Give(game, game.Alice, name);
        if (label == "fuse") game.Script(game.Alice).QueueModes(0, 1);
        var original = await CastAs(game, card, label, mana, targets);
        var types = CurrentCharacteristics.Types(original.Card).ToArray();
        var value = ((Card)original.Card).ManaCostValue.TotalValue;
        var colors = CardColors.GetColors(original.Card).ToArray();
        var copy = await Flare(game, original, targets);

        await Remove(game, original, removal);

        card.Zone.Should().Be(to);
        var second = await Flare(game, copy, targets);
        foreach (var spell in new[] { copy, second })
        {
            spell.Card.Name.Should().Be(face);
            CurrentCharacteristics.Types(spell.Card).Should().BeEquivalentTo(types);
            ((Card)spell.Card).ManaCostValue.TotalValue.Should().Be(value);
            CardColors.GetColors(spell.Card).Should().BeEquivalentTo(colors);
        }
        var life = bob.LifeTotal;
        var library = game.Alice.Zones.Library.GetCards().Count();
        await game.ResolveAsync();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        // Both copies did what the face says, once each.
        (life - bob.LifeTotal).Should().Be(face switch { "Fire" => 4, "Spikefield Hazard" => 2, _ => 0 });
        (library - game.Alice.Zones.Library.GetCards().Count()).Should().Be(face == "Ice" ? 2 : 0);
        foreach (var target in targets.OfType<Permanent>())
            (face == "Ice" ? target.IsTapped : target.Zone == ZoneType.Graveyard).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADelayedCopyKeepsTheFaceOfACastThatLeftBeforeItResolved(int seats)
    {
        using var game = NewGame(seats);
        await game.EnterAsync(game.Alice, "Sea Gate Stormcaller");
        await game.ResolveAsync();
        var card = Give(game, game.Alice, Flush);
        var original = await CastAs(game, card, "Flush Out", "1R");

        await Remove(game, original, "Counterspell");
        card.Zone.Should().Be(ZoneType.Graveyard);
        await ResolveTop(game);

        var copy = Top(game);
        copy.IsCopy.Should().BeTrue("the delayed ability copies the spell as it last was (CR 608.2h)");
        IsSpellOf(copy, "Flush Out", CardType.Sorcery);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard, "a copy of an Omen shuffles no card (CR 707.10)");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StormCopiesTheFaceOfASpellThatLeft(int seats)
    {
        using var game = NewGame(seats);
        var opt = Give(game, game.Alice, "Opt");
        game.AddMana(game.Alice, "U");
        (await game.CastAsync(game.Alice, opt)).Should().BeTrue();
        await game.ResolveAsync();
        var card = Give(game, game.Alice, Frolic);
        card.AddAbility(StormHelper.Build(card, game.Alice));
        var original = await CastAs(game, card, "Fungus Frolic", "2G");

        await Remove(game, original, "Counterspell");
        await ResolveTop(game);

        IsSpellOf(Top(game), "Fungus Frolic", CardType.Instant);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheCreatureHalfIsACreatureSpell(int seats)
    {
        using var game = NewGame(seats);
        var card = Give(game, game.Alice, Frolic);
        game.AddMana(game.Alice, "3G");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        var original = Top(game);
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original);
        var copy = Top(game);

        await Remove(game, original, "Counterspell");

        IsSpellOf(copy, "Brightcap Badger", CardType.Creature);
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Should().ContainSingle(c => c.Name == "Brightcap Badger" && c.IsToken);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkCarriesTheFaceOfTheCopyAndOfTheCast(int seats)
    {
        using var game = NewGame(seats);
        var card = Give(game, game.Alice, Frolic);
        var original = await CastAs(game, card, "Fungus Frolic", "2G");
        var beforeCopy = Fork(game);
        await Flare(game, original);
        await Remove(game, original, "Counterspell");

        var afterCopy = Fork(game);
        IsSpellOf((Spell)afterCopy.Game.Services.Stack.Top!, "Fungus Frolic", CardType.Instant);

        using (beforeCopy.Game.EnterScope())
        {
            var forked = (Spell)beforeCopy.Game.Services.Stack.Top!;
            beforeCopy.Game.Services.Zones.MoveCard(forked.Card, ZoneType.Stack, ZoneType.Graveyard);
            SpellCopier.PushCopyOfTopSpell(beforeCopy.Game.Services.Stack, forked);
            IsSpellOf((Spell)beforeCopy.Game.Services.Stack.Top!, "Fungus Frolic", CardType.Instant);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAModalBackFaceSpellKeepsThatFace(int seats)
    {
        using var game = NewGame(seats);
        var card = Give(game, game.Alice, "Birgi, God of Storytelling // Harnfel, Horn of Bounty");
        var original = await CastAs(game, card, "Harnfel", "4R");
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original);
        var copy = Top(game);

        await Remove(game, original, "Counterspell");

        IsSpellOf(copy, "Harnfel, Horn of Bounty", CardType.Artifact);
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Harnfel, Horn of Bounty");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastOrCopyTriggersSeeTheCopyOfTheCopy(int seats)
    {
        using var game = NewGame(seats);
        await game.EnterAsync(game.Alice, "Archmage Emeritus");
        await game.ResolveAsync();
        var card = Give(game, game.Alice, Frolic);
        var library = game.Alice.Zones.Library.GetCards().Count();
        var original = await CastAs(game, card, "Fungus Frolic", "2G");
        var copy = await Flare(game, original);
        await Remove(game, original, "Counterspell");
        await Flare(game, copy);

        await game.ResolveAsync();

        game.Alice.Zones.Library.GetCards().Count().Should().Be(library - 5,
            "three casts of Alice's and two copies, the second a copy of the copy, each draw a card");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAdventureCastFromExileByAnotherPlayerKeepsItsFace(int seats)
    {
        using var game = NewGame(seats);
        var owner = Last(game);
        var card = Give(game, owner, Frolic, ZoneType.Exile);
        ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.ItsManaCost);
        var original = await CastAs(game, card, "Fungus Frolic", "2G");
        var copy = await Flare(game, original);

        await Remove(game, original, "Counterspell");

        card.Zone.Should().Be(ZoneType.Graveyard);
        card.Owner.Should().BeSameAs(owner);
        IsSpellOf(copy, "Fungus Frolic", CardType.Instant);
        IsSpellOf(await Flare(game, copy), "Fungus Frolic", CardType.Instant);
    }

    [Fact]
    public async Task ACardWithOneFaceKeepsNothing_AndItsCopyHoldsTheSameCard()
    {
        using var game = NewGame(2);
        var opt = Give(game, game.Alice, "Opt");
        game.AddMana(game.Alice, "U");
        (await game.CastAsync(game.Alice, opt)).Should().BeTrue();
        var original = Top(game);

        original.CopyObservation.Should().BeNull("a cast of a card with one face pays for no kept values");
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original);
        Top(game).Card.Should().BeSameAs(opt);
        Top(game).RetainedCopyValues.Should().BeNull();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAKickedSpellIsKickedAfterTheOriginalLeaves(int seats)
    {
        using var game = NewGame(seats);
        var card = Give(game, game.Alice, "Field Research");
        game.AddMana(game.Alice, "2U");
        game.AddMana(game.Alice, "2U");
        var kicker = PrintedCastCosts.Kicker(card)!;
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker]))).Should().BeTrue();
        var copy = await Flare(game, Top(game));
        await Remove(game, game.Services.Stack.GetAll().OfType<Spell>().First(), "Counterspell");
        var hand = game.Alice.Zones.Hand.GetCards().Count();

        await ResolveTop(game);

        copy.WasKicked.Should().BeTrue("a copy has the decisions made for the spell (CR 707.10)");
        game.Alice.Zones.Hand.GetCards().Count().Should().Be(hand + 3);
    }

    /// <summary>A save is the seed and the commands, played again: the copy, its face and what it then does come back.</summary>
    [Theory]
    [InlineData(Frolic, "Fungus Frolic", CardType.Instant, "Counterspell", ZoneType.Graveyard, 2)]
    [InlineData(Frolic, "Fungus Frolic", CardType.Instant, "Remand", ZoneType.Hand, 4)]
    [InlineData(Flush, "Flush Out", CardType.Sorcery, "Counterspell", ZoneType.Graveyard, 4)]
    public async Task ASavedGameReplaysTheCopyWithItsFace(
        string name, string face, CardType type, string removal, ZoneType to, int seats)
    {
        const int Seed = 7044;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, name);
        var flare = table.In(table.Alice, ZoneType.Hand, "Flare of Duplication");
        var counter = table.In(table.Bob, ZoneType.Hand, removal);
        GameSnapshot? saved = null;
        Guid copyId = default;

        await table.RunAsync(prompt =>
        {
            Save();
            if (saved is not null) return null;
            if (card.Zone == ZoneType.Hand && counter.Zone == ZoneType.Hand
                && prompt.LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == card.InstanceId
                    && o.Kind == CastOptions.AdventureKind) is { } option)
                return new CastSpellCommand(card.InstanceId, [], null, null, option.Id);
            if (flare.Zone == ZoneType.Hand && live.LiveStack.Top is Spell cast && cast.Card == card)
            {
                table.PreferTargets.Add(cast.Id);
                return LiveTable.Cast(flare);
            }
            return null;
        }, _ =>
        {
            Save();
            if (counter.Zone != ZoneType.Hand || live.LiveStack.Top is not Spell { IsCopy: true }) return null;
            table.PreferTargets.Clear();
            table.PreferTargets.Add(live.LiveStack.GetAll().OfType<Spell>().Single(s => !s.IsCopy).Id);
            return LiveTable.Cast(counter);
        });

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull("the original left while its copy was on the stack");
        using var replay = await Replay(saved!);
        var copy = replay.LiveStack.Top.Should().BeOfType<Spell>().Subject;
        copy.IsCopy.Should().BeTrue();
        copy.Id.Should().Be(copyId);
        IsSpellOf(copy, face, type);

        using var finished = await Replay(live.SaveSnapshot());
        finished.LiveStack.IsEmpty.Should().BeTrue();
        Board(finished).Should().Equal(Board(live), "the replayed copy does what the copy did");

        void Save()
        {
            if (saved is not null || card.Zone != to || live.LiveStack.Top is not Spell { IsCopy: true } top) return;
            IsSpellOf(top, face, type);
            copyId = top.Id;
            saved = live.SaveSnapshot();
        }

        static string[] Board(GameFacade facade) =>
            [.. facade.Seats.SelectMany(p => new[] { ZoneType.Battlefield, ZoneType.Hand, ZoneType.Graveyard, ZoneType.Exile }
                .SelectMany(z => p.Zones.GetZone(z).GetCards().Select(c => $"{p.Name} {z} {c.Name}")).Append($"{p.Name} {p.LifeTotal}"))];

        LiveTable Position()
        {
            var alice = new Seat(Hand: [name, "Flare of Duplication"], Battlefield:
                ["Forest", "Forest", "Forest", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]);
            var bob = new Seat(Hand: [removal], Battlefield: ["Island", "Island", "Island"], Library: ["Island"]);
            var made = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            made.KeepOpeningHands = true;
            return made;
        }

        async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }

    private static SandboxGame Fork(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        return SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
    }
}
