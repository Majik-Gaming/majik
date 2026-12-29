using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CascadeEdgesInAGameTests
{
    private const string Elf = "Bloodbraid Elf";
    private const string Bears = "Grizzly Bears";
    private const string Nexus = "Maelstrom Nexus";

    // CR 109.5, 702.85a. "Your library" is that of the player who casts the spell, not of the card's owner.
    [Fact]
    public async Task ACascadeSpellCastByAnotherPlayerSearchesTheCastersLibrary()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var mine = game.Place(alice, Bears, ZoneType.Library);
        var theirs = game.Place(bob, "Hill Giant", ZoneType.Library);
        var elf = game.Place(bob, Elf, ZoneType.Exile);
        await CastFromExile(game, alice, elf, "2RG");
        Assert.Single(Cascades(game));
        game.Script(alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, mine.Zone);
        Assert.Same(alice, mine.Controller);
        Assert.Equal(ZoneType.Library, theirs.Zone);
    }

    // CR 601.2a, 702.85a. The card cascade finds is cast from exile: the first such cast each turn, and only it.
    [Fact]
    public async Task TheSpellCascadeCastsFromExileIsTheFirstForWildMagicSorcerer()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        game.Place(alice, "Wild-Magic Sorcerer");
        var first = game.Place(alice, "Centaur Courser", ZoneType.Library);
        var second = game.Place(alice, Bears, ZoneType.Library);
        var third = game.Place(alice, "Savannah Lions", ZoneType.Library);
        for (var i = 0; i < 3; i++) game.Script(alice).QueueYesNo(true);
        await ScenarioKit.Cast(game, alice, Elf, "2RG");
        Assert.Single(Cascades(game));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(ZoneType.Library, third.Zone);
    }

    // CR 601.2h-i. A provider sacrificed to pay for the spell gives it nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProviderSacrificedForTheSpellGivesNothing(bool provider)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        await ScenarioKit.Cast(game, alice, "Lightning Bolt", "R", bob);
        await game.ResolveAsync();
        var abaddon = game.Place(alice, "Abaddon the Despoiler");
        var paid = provider ? abaddon : game.Place(alice, Bears);
        if (!provider) game.Script(alice).QueueChoice(_ => [paid]);
        await ScenarioKit.Cast(game, alice, "Village Rites", "B");

        Assert.Equal(ZoneType.Graveyard, paid.Zone);
        Assert.Equal(provider ? 0 : 1, Cascades(game).Count);
    }

    [Fact]
    public async Task EveryProviderGivesItsOwnInstance_ForYourSpellsOnly_AndOnlyForTheFirst()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        await ScenarioKit.Cast(game, bob, "Lightning Bolt", "R", alice);
        await game.ResolveAsync();
        game.Place(alice, Nexus);
        game.Place(alice, Nexus);
        await ScenarioKit.Cast(game, alice, "Lightning Bolt", "R", bob);
        Assert.Equal(2, Cascades(game).Count);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, alice, "Lightning Bolt", "R", bob);
        Assert.Empty(Cascades(game));
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, bob, "Lightning Bolt", "R", alice);
        Assert.Empty(Cascades(game));
    }

    // CR 109.5. The controller now, not the owner.
    [Fact]
    public async Task AStolenProviderWorksForItsNewController()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        ScenarioKit.Steal(game, alice, bob, Nexus);
        await ScenarioKit.Cast(game, alice, "Lightning Bolt", "R", bob);
        Assert.Empty(Cascades(game));
        await ScenarioKit.Cast(game, bob, "Lightning Bolt", "R", alice);
        Assert.Same(bob, Assert.Single(Cascades(game)).Controller);
    }

    [Fact]
    public async Task AnInstanceIsGivenToASpellCastFromAGraveyard()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        game.Place(alice, Nexus);
        var looting = game.Place(alice, "Faithless Looting", ZoneType.Graveyard);
        game.AddMana(alice, "2R");
        Assert.True(await game.ActAsync(alice, new PriorityAction.CastSpell(looting, [],
            AlternativeCost: new FlashbackAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("{2}{R}")))));
        Assert.Single(Cascades(game));
    }

    // CR 707.2, 613.1f. A copy of the provider gives; one that lost its abilities doesn't.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheProviderGivesAndABlankedOneDoesNot(bool blanked)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        var original = game.Place(game.Bob, "Wild-Magic Sorcerer");
        game.Script(alice).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(alice, "Clone");
        Assert.Equal(original.Name, game.Services.Effects.Compute(clone).Name);
        if (blanked)
        {
            game.Place(game.Bob, "Forest", ZoneType.Library);
            game.Enter(game.Bob, "Dress Down");
            await game.ResolveAsync();
        }
        var bears = game.Place(alice, Bears, ZoneType.Exile);
        await CastFromExile(game, alice, bears, "1G");
        Assert.Equal(blanked ? 0 : 1, Cascades(game).Count);
    }

    // CR 712.8, 716.3b. What is judged is the spell as it is on the stack.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task AFaceIsJudgedByWhatItIsOnTheStack(bool back, int expected)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        game.Place(alice, "Abaddon the Despoiler");
        var birgi = game.Place(alice, "Birgi, God of Storytelling", ZoneType.Hand);
        game.AddMana(alice, "4RR");
        await ScenarioKit.Cast(game, alice, "Lightning Bolt", "R", game.Bob);
        await game.ResolveAsync();
        Assert.True(await game.ActAsync(alice, new PriorityAction.CastSpell(birgi, [], MdfcBackFace: back)));
        var cast = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        Assert.Equal(back ? 5 : 3, Majik.Core.Rules.SpellManaValue.Of(cast));
        Assert.Equal(expected, Cascades(game).Count);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AnAdventureIsASorceryForQuandrix(bool adventure, int expected)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        game.Place(alice, "Quandrix, the Proof");
        var giant = game.Place(alice, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(alice, "2R");
        if (adventure) game.Script(alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(alice, adventure
            ? new(giant, [], AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!)) : new PriorityAction.CastSpell(giant, [])));
        Assert.Equal(expected, Cascades(game).Count);
        if (adventure) Assert.Equal(2, Cascades(game)[0].TriggeringAmount);
    }

    // CR 702.85a. Of a double-faced card with one face below the bound only that face is offered.
    [Theory]
    [InlineData(4, 1)]
    [InlineData(6, 2)]
    public void AFaceAtOrAboveTheBoundIsNotOffered(int bound, int faces)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        var birgi = game.Place(alice, "Birgi, God of Storytelling", ZoneType.Exile);
        var ways = Majik.Core.Game.Casting.ResolvingCasts.Ways(birgi, alice, EffectCast.WithoutPaying(bound),
            game.Context(alice), game.Services.Effects, out _);
        Assert.Equal(faces, ways.Count);
    }

    // CR 118.9c, 202.3b. Cast for nothing, the found spell still has its printed value for its own cascade.
    [Fact]
    public async Task AFoundCascadeSpellCascadesForItsOwnPrintedValue()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var target = game.Place(bob, "Colossal Dreadmaw");
        var elf = game.Place(alice, Elf, ZoneType.Library);
        var four = game.Place(alice, "Hill Giant", ZoneType.Library);
        var three = game.Place(alice, "Centaur Courser", ZoneType.Library);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueYesNo(true);
        await ScenarioKit.Cast(game, alice, "Bituminous Blast", "3BR", target);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, elf.Zone);
        Assert.Equal(ZoneType.Library, four.Zone);
        Assert.Equal(ZoneType.Battlefield, three.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    // CR 707.10, 707.12. A copy that is put onto the stack isn't cast; one that is cast is.
    [Fact]
    public async Task ACopiedSpellDoesNotCascadeAndACastCopyDoes()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        await ScenarioKit.Cast(game, alice, "Violent Outburst", "1RG");
        Assert.Single(Cascades(game));
        var spell = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
        await ScenarioKit.Cast(game, alice, "Twincast", "UU", spell);
        await game.ResolveAsync();
        Assert.Empty(Cascades(game));

        var outburst = game.Place(alice, "Violent Outburst", ZoneType.Graveyard);
        game.AddMana(alice, "1RG");
        var hit = game.Place(alice, Bears, ZoneType.Library);
        alice.Zones.Library.RemoveCard(hit);
        alice.Zones.Library.InsertCardAt(0, hit);
        for (var i = 0; i < 2; i++) game.Script(alice).QueueYesNo(true);
        game.PushSpell(alice, game.Place(alice, "Divination", ZoneType.Stack),
            new Effect("Cast a copy", rc => new ValueTask(Majik.Core.Primitives.CardCopies.MayCastCopyAsync(rc, alice, outburst))));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, hit.Zone);
    }

    // CR 400.7. In a copy of the game a provider that leaves and comes back gives one instance again, not two.
    [Fact]
    public async Task AProviderThatLeavesAndReturnsInACopyGivesOnce()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        var nexus = game.Place(alice, Nexus);
        var bears = game.Place(alice, Bears, ZoneType.Hand);
        game.AddMana(alice, "1G");
        var copy = SandboxGame.From(game.Players, new GameRandom(3), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (copy.Driver.Open())
        {
            var theirs = copy.State.CardMap[nexus.InstanceId];
            copy.Game.Services.Zones.MoveCard(theirs, ZoneType.Battlefield, ZoneType.Exile);
            Assert.Empty(copy.Game.Services.Effects.SpellKeywordGrants ?? []);
            copy.Game.Services.Zones.MoveCard(theirs, ZoneType.Exile, ZoneType.Battlefield);
            Assert.Single(copy.Game.Services.Effects.SpellKeywordGrants ?? []);
            var mine = copy.State.PlayerFor(alice);
            Assert.True(await copy.Driver.ActAsync(mine, new PriorityAction.CastSpell(copy.State.CardMap[bears.InstanceId], [])));
            Assert.Single(copy.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(), IsCascade);
        }
        Assert.Single(game.Services.Effects.SpellKeywordGrants ?? []);
    }

    // CR 702.85c. Countering one trigger leaves the others.
    [Fact]
    public async Task CounteringOneInstanceLeavesTheOthers()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var hits = Enumerable.Range(0, 4).Select(_ => game.Place(alice, Bears, ZoneType.Library)).ToArray();
        for (var i = 0; i < 4; i++) game.Script(alice).QueueYesNo(true);
        await ScenarioKit.Cast(game, alice, "Apex Devastator", "8GG");
        StormKeywordProofTests.PutTriggersOnStack(game);
        Assert.Equal(4, Cascades(game).Count);
        await ScenarioKit.Cast(game, bob, "Stifle", "U", Cascades(game)[0]);
        await game.ResolveAsync();
        Assert.Equal(3, hits.Count(hit => hit.Zone == ZoneType.Battlefield));
    }

    // CR 601.3. No instant timing under Teferi, and a spell its tax makes unpayable.
    [Theory]
    [InlineData("Teferi, Time Raveler", Bears)]
    [InlineData("Thalia, Guardian of Thraben", "Divination")]
    public async Task WhatARuleForbidsIsNotOfferedAndStaysInTheLibrary(string obstacle, string found)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        game.Place(bob, obstacle);
        var hit = game.Place(alice, found, ZoneType.Library);
        await ScenarioKit.Cast(game, alice, Elf, "2RG");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Library, hit.Zone);
        Assert.NotEmpty(game.Script(alice).UnavailableCasts);
        Assert.Empty(game.Script(bob).UnavailableCasts);
    }

    private static bool IsCascade(TriggeredAbility trigger) => trigger.KeywordName == CascadeHelper.Keyword;

    private static List<TriggeredAbility> Cascades(TestGame game)
    {
        StormKeywordProofTests.PutTriggersOnStack(game);
        return [.. game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(IsCascade)];
    }

    private static async Task CastFromExile(TestGame game, Player caster, Card card, string mana)
    {
        card.GrantRuntimeExileCast(caster, PermittedCastPrice.ItsManaCost);
        game.AddMana(caster, mana);
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new ExileCastAlternativeCost("Cast from exile", card.RuntimeExileCastCost!))));
    }
}
