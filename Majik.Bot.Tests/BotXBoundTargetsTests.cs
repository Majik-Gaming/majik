using Majik.Bot.Search;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 601.2b-c: the chosen X and a worthwhile legal target must fit the same cast.</summary>
public sealed class BotXBoundTargetsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpellBlast_OnlyOffersAnXThatReachesAnOpposingSpell(bool payable)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.Place(game.Alice, "Monastery Swiftspear");
        var blast = game.Place(game.Alice, "Spell Blast", ZoneType.Hand);
        game.AddMana(game.Alice, "UUU");
        var cheap = payable ? game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand)) : null;
        game.PushSpell(game.Bob, game.Place(game.Bob, "Inspiration", ZoneType.Hand));

        var offered = LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Where(cast => ReferenceEquals(cast.Card, blast));
        if (!payable)
        {
            Assert.Empty(offered);
            return;
        }

        Assert.True(await game.ActAsync(game.Alice, Assert.Single(offered)));
        var counter = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(1, counter.ChosenX);
        Assert.Same(cheap, Assert.Single(counter.ChosenTargets));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KozileksCommand_OffersItsBoundedModeOnlyWithAWorthwhileTarget(bool enemyWithinReach)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest", "Forest"]));
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.AddMana(game.Alice, "CCC");
        game.Place(game.Alice, "Raging Goblin");
        var enemy = game.Place(game.Bob, enemyWithinReach ? "Llanowar Elves" : "Grizzly Bears");
        var command = game.Place(game.Alice, "Kozilek's Command", ZoneType.Hand);

        Assert.True(await game.CastAsync(game.Alice, command));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(1, spell.ChosenX);
        Assert.Equal(enemyWithinReach, spell.ChosenTargets.Contains(enemy));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ASecondModeUsesTheSameForecastAsTheAnnouncedX(bool client, bool enemyWithinReach)
    {
        const string name = "Abrade";
        var target = TargetSpec.CreaturePermanent with
        {
            Filter = TargetSpec.CreaturePermanent.Filter.WithAnnouncedManaValue(atLeast: false),
            Description = "target creature with mana value X or less",
        };
        var definition = CardDefinition.Instant(name, "{X}{R}").WithSpell(new SpellDef(default,
            new EffectDef.Modal(1, 2, Seq.Of(
                new ModeDef("Destroy target creature with mana value X or less.", Seq.Of(target), new EffectDef.Destroy(new Affected.Target(0))),
                new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1))))))).Build();
        using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain", "Mountain"]),
            definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Default", 1) : new HeuristicBotAgent());
        game.AddMana(game.Alice, "RR");
        var own = game.Place(game.Alice, "Raging Goblin");
        var enemy = game.Place(game.Bob, enemyWithinReach ? "Llanowar Elves" : "Grizzly Bears");
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        Assert.True(await game.CastAsync(game.Alice, card));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        if (enemyWithinReach)
        {
            Assert.Equal(1, spell.ChosenX);
            Assert.Same(enemy, Assert.Single(spell.ChosenTargets));
        }
        else Assert.DoesNotContain(spell.ChosenTargets, candidate => candidate is not null);
        var librarySize = game.Alice.Zones.Library.Count;
        await game.ResolveAsync();
        Assert.Equal(librarySize - 1, game.Alice.Zones.Library.Count);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(enemyWithinReach ? ZoneType.Graveyard : ZoneType.Battlefield, enemy.Zone);
    }

    [Fact]
    public async Task GreaterBound_FromTheTypedFilter_EvenWhenItsLabelOmitsTheBound()
    {
        // The pool has no spell with this bound. Give Counterspell's test definition the typed rider.
        const string name = "Counterspell";
        var target = new TargetSpec(Selector.Spells(ObjectFilter.SpellManaValueAtLeastX), 1, 1, TargetRules.None)
        {
            Description = "target spell",
        };
        var definition = CardDefinition.Instant(name, "{X}{U}")
            .WithSpell(new SpellDef(Seq.Of(target), new EffectDef.CounterSpell(0))).Build();
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        game.SetTurn(game.Bob);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.AddMana(game.Alice, "UUUUU");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var theirs = game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.PushSpell(game.Alice, game.Place(game.Alice, "Inspiration", ZoneType.Hand));

        Assert.True(await game.CastAsync(game.Alice, card));
        var counter = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(1, counter.ChosenX);
        Assert.Same(theirs, Assert.Single(counter.ChosenTargets));
    }

    [Fact]
    public async Task GraveyardTarget_CanRequireSpendingLessThanAllAvailableMana()
    {
        const string name = "Raise Dead";
        var target = new TargetSpec(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Is(CardType.Creature))
            .WithAnnouncedManaValue(atLeast: true), 1, 1, TargetRules.None) { Description = "target creature card in a graveyard" };
        var definition = CardDefinition.Sorcery(name, "{X}{B}")
            .WithSpell(new SpellDef(Seq.Of(target),
                new EffectDef.ReturnFromGraveyard(new Affected.Target(0), new ReturnTo.Battlefield()))).Build();
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.AddMana(game.Alice, "BBBBB");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);

        Assert.True(await game.CastAsync(game.Alice, card));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(2, spell.ChosenX);
        Assert.Same(bears, Assert.Single(spell.ChosenTargets));
    }

    // CR 601.2f: three mana pay for X = 4 when two reductions take {2} off the total.
    [Fact]
    public async Task AReductionPaysForAnXAboveTheManaThereIs()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.Place(game.Alice, "Goblin Electromancer");
        game.Place(game.Alice, "Goblin Electromancer");
        var blast = game.Place(game.Alice, "Spell Blast", ZoneType.Hand);
        game.AddMana(game.Alice, "UUU");
        game.PushSpell(game.Bob, game.Place(game.Bob, "Inspiration", ZoneType.Hand));

        var offered = LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Where(cast => ReferenceEquals(cast.Card, blast));
        Assert.True(await game.ActAsync(game.Alice, Assert.Single(offered)));
        Assert.Equal(4, Assert.IsType<Spell>(game.Services.Stack.Top).ChosenX);
    }

    // CR 107.3b: a spell cast free as another resolves has X = 0, so it needs a spell of mana value 0 to name.
    [Theory]
    [InlineData("Opt", ZoneType.Hand)]
    [InlineData("Ornithopter", ZoneType.Graveyard)]
    public async Task AFreeCast_NamesOnlyASpellOfManaValueZero(string theirs, ZoneType ends)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        var blast = game.Place(game.Alice, "Spell Blast", ZoneType.Hand);
        var dominance = game.Place(game.Alice, "Electrodominance", ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        game.PushSpell(game.Bob, game.Place(game.Bob, theirs, ZoneType.Hand));

        Assert.True(await game.CastAsync(game.Alice, dominance));
        await game.ResolveAsync();

        Assert.Equal(ends, blast.Zone);
    }

    // The wording "different mana value X or less" is a bound as well, on any number of targets (CR 601.2c).
    [Theory]
    [InlineData("Air Elemental", 0)]
    [InlineData("Llanowar Elves", 1)]
    public async Task ABoundOnAnyNumberOfTargets_IsCastOnlyForACardWithinReach(string buried, int returned)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        var card = game.Place(game.Alice, "Agadeem's Awakening", ZoneType.Hand);
        game.Place(game.Alice, buried, ZoneType.Graveyard);
        game.AddMana(game.Alice, "BBBBB");

        var cast = LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().FirstOrDefault(cast => ReferenceEquals(cast.Card, card) && cast.MdfcBackFace != true);
        Assert.Equal(returned > 0, cast is not null);
        if (cast is null) return;
        Assert.True(await game.ActAsync(game.Alice, cast));
        Assert.Equal(returned, Assert.IsType<Spell>(game.Services.Stack.Top).ChosenTargets.Count);
    }
}
