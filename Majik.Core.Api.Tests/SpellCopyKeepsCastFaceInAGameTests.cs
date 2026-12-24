using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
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
/// from the start, whatever becomes of the card (CR 715.3b, 709.3, 712.8).
/// </summary>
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
            option = options.Should().ContainSingle(o => o.Label.Contains(label),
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
        CurrentTypes.Types(copy.Card).Should().Equal(type);
    }

    [Theory]
    [InlineData(Frolic, "Fungus Frolic", "2G", 2, "Counterspell", ZoneType.Graveyard)]
    [InlineData(Frolic, "Fungus Frolic", "2G", 4, "Counterspell", ZoneType.Graveyard)]
    [InlineData(Frolic, "Fungus Frolic", "2G", 2, "Remand", ZoneType.Hand)]
    [InlineData(Frolic, "Fungus Frolic", "2G", 4, "Dissipate", ZoneType.Exile)]
    [InlineData(Flush, "Flush Out", "1R", 2, "Counterspell", ZoneType.Graveyard)]
    [InlineData(Flush, "Flush Out", "1R", 4, "Counterspell", ZoneType.Graveyard)]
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
        await game.ResolveAsync();
        card.Zone.Should().Be(to, "a copy moves no card (CR 707.10a)");
    }

    [Theory]
    [InlineData("Fire // Ice", "Cast Fire", "1R", 2, "Fire")]
    [InlineData("Fire // Ice", "Cast Ice", "1U", 4, "Ice")]
    [InlineData("Wear // Tear", "fuse", "1RW", 2, "Wear // Tear")]
    [InlineData("Spikefield Hazard // Spikefield Cave", "Cast Spikefield Hazard", "R", 4, "Spikefield Hazard")]
    public async Task ASplitFusedOrModalCopyKeepsItsFace(string name, string label, string mana, int seats, string face)
    {
        using var game = NewGame(seats);
        var bob = game.Bob;
        object[] targets = label switch
        {
            "Cast Fire" or "Cast Spikefield Hazard" => [bob],
            "Cast Ice" => [Give(game, bob, "Grizzly Bears", ZoneType.Battlefield)],
            "fuse" => [Give(game, bob, "Sol Ring", ZoneType.Battlefield), Give(game, bob, "Glorious Anthem", ZoneType.Battlefield)],
            _ => [],
        };
        var card = Give(game, game.Alice, name);
        if (label == "fuse") game.Script(game.Alice).QueueModes(0, 1);
        var original = await CastAs(game, card, label, mana, targets);
        var types = CurrentTypes.Types(original.Card).ToArray();
        var value = ((Card)original.Card).ManaCostValue.TotalValue;
        var copy = await Flare(game, original, targets);

        await Remove(game, original, "Counterspell");

        var second = await Flare(game, copy, targets);
        foreach (var spell in new[] { copy, second })
        {
            spell.Card.Name.Should().Be(face);
            CurrentTypes.Types(spell.Card).Should().BeEquivalentTo(types);
            ((Card)spell.Card).ManaCostValue.TotalValue.Should().Be(value);
        }
        await game.ResolveAsync();
        game.Services.Stack.IsEmpty.Should().BeTrue();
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

    private static SandboxGame Fork(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        return SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
    }
}
