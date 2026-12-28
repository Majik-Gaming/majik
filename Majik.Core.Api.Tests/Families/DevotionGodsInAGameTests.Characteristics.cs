using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DevotionGodsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void DevotionUsesCopiableManaCostsAndTheCurrentController(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Klothys);
        var hybrid = (Permanent)game.Place(you, "Burning-Tree Emissary");
        var front = CardDefinition.Creature("Fixture Front", "{2/G}", 2, 2).Build().Faces[0];
        var back = CardDefinition.Creature("Fixture Back", "", 3, 3).Build().Faces[0];
        var transforming = game.Place(you, (Permanent)DefinitionBuild.Build(
            new CardDefinition("Fixture Front // Fixture Back", Layout.Transform, Seq.Of(front, back)), you));
        var phyrexian = game.Place(you, new Creature("Fixture Phyrexian", "{G/P}{G/P}", 2, 2));

        Assert.Equal(7, Devotion.To(you, ManaColor.Red, ManaColor.Green));
        Assert.True(source.IsEffectivelyCreature());
        // CR 202.3b, 712.6d: the back face keeps the mana value of the front and has no mana symbols.
        Assert.True(Transforming.Transform(ResolutionContext.For(you, null, game.Context(), null), transforming));
        Assert.Equal(2, transforming.GetEffectiveManaValue());
        Assert.Equal(6, Devotion.To(you, ManaColor.Red, ManaColor.Green));
        Assert.False(source.IsEffectivelyCreature());

        var aura = (Permanent)game.Place(you, "Rancor");
        var opponent = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        aura.AttachTo(opponent);
        Assert.Equal(7, Devotion.To(you, ManaColor.Red, ManaColor.Green));
        Assert.True(source.IsEffectivelyCreature());

        phyrexian.MarkFaceDown();
        Assert.False(source.IsEffectivelyCreature());
        phyrexian.TurnFaceUp();
        Assert.True(source.IsEffectivelyCreature());

        var copy = CopyEffects.RegisterCopy(game.Services.Effects, hybrid, opponent);
        Assert.False(source.IsEffectivelyCreature());
        game.Services.Effects.Unregister(copy);
        Assert.True(source.IsEffectivelyCreature());

        var fork = GameStateCloner.Clone(game.Players);
        var forkedGod = (Permanent)fork.CardMap[source.InstanceId];
        var forkedAura = (Permanent)fork.CardMap[aura.InstanceId];
        Assert.True(forkedGod.IsEffectivelyCreature());
        using (fork.Players[0].Game!.EnterScope()) forkedAura.ChangeController(fork.Players[1]);
        Assert.False(forkedGod.IsEffectivelyCreature());
        Assert.True(source.IsEffectivelyCreature());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoLifelinkCreaturesProduceTwoCountersOnHeliod(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var heliod = (Permanent)game.Place(you, Heliod);
        var one = (Creature)game.Place(you, "Child of Night");
        var two = (Creature)game.Place(you, "Child of Night");
        game.Script(you).QueueAttackers(new CombatPlan([
            new AttackerDeclaration(one, game.Bob), new AttackerDeclaration(two, game.Bob),
        ]));
        game.Script(you).QueueTargets([heliod]);
        game.Script(you).QueueTargets([heliod]);
        var gains = game.Record<LifeChangedEvent>();

        await game.RunTurnAsync(you);

        Assert.Equal(2, gains.Count(gain => gain.Player == you));
        Assert.Equal(2, heliod.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(heliod.IsEffectivelyCreature());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void LosingCreatureTypeLeavesDamageAndDetachesCreatureAttachments(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var heliod = (Permanent)game.Enter(you, Heliod);
        var anthem = game.Place(you, "Glorious Anthem");
        game.Place(you, "White Knight");
        Assert.True(heliod.IsEffectivelyCreature());
        Assert.True(heliod.HasSummoningSickness);
        var aura = (Permanent)game.Place(game.Bob, "Pacifism");
        aura.AttachTo(heliod);
        var equipment = (Permanent)game.Place(you, "Bonesplitter");
        equipment.AttachTo(heliod);
        heliod.MarkDamage(2);

        game.Leave(anthem, ZoneType.Exile);
        game.CheckStateBasedActions();
        Assert.False(heliod.IsEffectivelyCreature());
        Assert.Equal(2, heliod.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Null(equipment.AttachedTo);

        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(heliod));
        Assert.False(heliod.IsEffectivelyCreature());
        Assert.False(heliod.HasEffectiveKeyword("Indestructible"));
        game.Enter(you, "Glorious Anthem");
        Assert.True(heliod.IsEffectivelyCreature());
        Assert.True(heliod.HasSummoningSickness);
        Assert.Equal(2, heliod.MarkedDamage);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfHeliodKeepsItsAddedArtifactTypeAcrossDevotionChanges(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var original = (Permanent)game.Place(game.Bob, Heliod);
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Glorious Anthem");
        Assert.True(original.IsEffectivelyCreature());

        game.Script(you).QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, original)));
        var metamorph = (Permanent)game.Place(you, "Phyrexian Metamorph", ZoneType.Hand);
        game.AddMana(you, "{3}{U}");
        Assert.True(await game.CastAsync(you, metamorph));
        await game.ResolveAsync();

        Assert.Equal(Heliod, game.Services.Effects.Compute(metamorph).Name);
        Assert.True(CurrentCharacteristics.HasType(metamorph, CardType.Artifact));
        Assert.True(CurrentCharacteristics.HasType(metamorph, CardType.Enchantment));
        Assert.False(metamorph.IsEffectivelyCreature());

        game.Enter(you, "Glorious Anthem");
        game.Enter(you, "Glorious Anthem");
        Assert.True(metamorph.IsEffectivelyCreature());
        Assert.True(CurrentCharacteristics.HasType(metamorph, CardType.Artifact));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureTutorAndAReanimationSpellFindTheGod(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var inLibrary = game.Place(you, Heliod, ZoneType.Library);
        var inGraveyard = (Permanent)game.Place(you, Heliod, ZoneType.Graveyard);
        var tutor = game.Place(you, "Worldly Tutor", ZoneType.Hand);
        var reanimation = game.Place(you, "Unearth", ZoneType.Hand);
        game.Script(you).QueueLibraryPick(cards => Assert.Single(cards, card => ReferenceEquals(card, inLibrary)));
        game.AddMana(you, "{G}{B}");

        Assert.True(await game.CastAsync(you, tutor));
        await game.ResolveAsync();
        Assert.Same(inLibrary, you.Zones.Library.GetCards().First());

        Assert.True(await game.CastAsync(you, reanimation, inGraveyard));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, inGraveyard.Zone);
        Assert.False(inGraveyard.IsEffectivelyCreature());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheGodIsACreatureInEveryZoneExceptTheBattlefield(int seats)
    {
        var opponent = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(format: GameFormat.Commander, alice: new(Commanders: [Heliod]), bob: opponent,
            carol: seats == 4 ? opponent : null, dave: seats == 4 ? opponent : null);
        game.SetTurn(game.Alice);
        var commander = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.CommandersOf(game.Alice)));
        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.True(CurrentCharacteristics.HasType(commander, CardType.Creature));
        foreach (var zone in new[] { ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard })
        {
            var card = game.Place(game.Alice, Heliod, zone);
            Assert.True(CurrentCharacteristics.HasType(card, CardType.Creature));
            Assert.True(CurrentCharacteristics.HasSubtype(card, CardSubtype.God));
        }

        game.AddMana(game.Alice, "{2}{W}");
        Assert.True(await game.CastAsync(game.Alice, commander));
        Assert.Equal(ZoneType.Stack, commander.Zone);
        Assert.True(CurrentCharacteristics.HasType(commander, CardType.Creature));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, commander.Zone);
        Assert.False(commander.IsEffectivelyCreature());
    }
}
