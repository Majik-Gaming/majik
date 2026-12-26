using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6121 — what the one typed damage effect does to each recipient "any target" offers (CR 115.4, 120.3), in real games:
/// a player loses life (a), a planeswalker loses loyalty (c), a creature has the damage marked (e), a battle loses
/// defense (h), and a creature that is also a planeswalker takes both, as one event whatever replaces it (CR 120.3c,
/// 120.3e). The spell is a built instant, so no pool card is admitted by it.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DealDamageRecipientsInAGameTests
{
    private const string Name = "Test Bolt";
    private const string Walker = "Karn, the Great Creator";
    private const string Siege = "Invasion of Gobakhan // Lightshield Array";

    private static async Task<Card> Cast(TestGame game, Player caster, int amount, object target)
    {
        var definition = CardDefinition.Instant(Name, "{2}{R}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.AnyTarget()),
                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)))).Build();
        var card = game.Place(caster, (Card)DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        game.AddMana(caster, "{2}{R}");
        (await game.CastAsync(caster, card, target)).Should().BeTrue($"{Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        return card;
    }

    [Fact]
    public async Task APlayer_LosesThatMuchLife_AndNothingElseIsDamaged()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Deck: ["Island"]), carol: new(Deck: ["Island"]));
        var bystander = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var walker = (Planeswalker)game.Place(game.Carol, Walker);
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, game.Bob);
        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.TargetPlayer.Should().BeSameAs(game.Bob);
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 17, 20), "CR 120.3a");
        (bystander.MarkedDamage, walker.Loyalty).Should().Be((0, 5));
    }

    [Fact]
    public async Task APlaneswalker_LosesThatMuchLoyalty_AndItsControllerLosesNoLife()
    {
        using var game = new TestGame();
        var walker = (Planeswalker)game.Place(game.Bob, Walker);
        var before = walker.Loyalty;
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, walker);
        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.TargetCard.Should().BeSameAs(walker);
        walker.Loyalty.Should().Be(before - 3, "CR 120.3c");
        walker.MarkedDamage.Should().Be(0, "a planeswalker that is no creature has no damage marked");
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ABattle_LosesThatMuchDefense_AndNothingIsMarkedOnIt()
    {
        using var game = new TestGame();
        var battle = (Permanent)game.Place(game.Bob, Siege);
        var before = battle.Counters.Count(CounterType.Defense);
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 2, battle);
        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.TargetCard.Should().BeSameAs(battle);
        battle.Counters.Count(CounterType.Defense).Should().Be(before - 2, "CR 120.3h");
        battle.MarkedDamage.Should().Be(0);
        game.Bob.LifeTotal.Should().Be(20);
    }

    private static void Animate(Permanent walker)
    {
        var effects = walker.Controller!.Game!.Services.Effects;
        effects.Register(TypeEffects.Animation(walker, []));
        effects.Register(PtEffects.AnimatedBasePt(walker, 3, 6));
        walker.IsEffectivelyCreature().Should().BeTrue();
        CurrentCharacteristics.HasType(walker, Majik.Core.Cards.Types.CardType.Planeswalker).Should().BeTrue();
    }

    private static Planeswalker CreatureWalker(TestGame game)
    {
        var walker = (Planeswalker)game.Place(game.Alice, Walker);
        Animate(walker);
        return walker;
    }

    [Fact]
    public async Task ACreatureThatIsAlsoAPlaneswalker_LosesLoyaltyAndIsMarked_InOneEvent()
    {
        using var game = new TestGame();
        var walker = CreatureWalker(game);
        var before = walker.Loyalty;
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, walker);
        await game.ResolveAsync();

        hits.Should().ContainSingle("one damage event for the one permanent (CR 120.3)").Which.Amount.Should().Be(3);
        (walker.Loyalty, walker.MarkedDamage).Should().Be((before - 3, 3), "both results (CR 120.3c, 120.3e)");
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task APreventionOfDamageToPlaneswalkers_StopsBothResultsOfACreaturePlaneswalker()
    {
        using var game = new TestGame();
        var walker = CreatureWalker(game);
        var before = walker.Loyalty;
        var asked = new List<DamageIntent>();
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (i, _) => { asked.Add(i); return i.TargetPlaneswalker is not null; }, (_, _) => null, tag: "prevent to planeswalkers"));
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, walker);
        await game.ResolveAsync();

        asked.Should().ContainSingle("one intent for the permanent");
        hits.Should().BeEmpty();
        (walker.Loyalty, walker.MarkedDamage).Should().Be((before, 0), "all of it is prevented, the loyalty as the marks (CR 615.1)");
    }

    [Fact]
    public async Task APreventionOfDamageToCreatures_StopsBothResultsOfACreaturePlaneswalkerToo()
    {
        using var game = new TestGame();
        var walker = CreatureWalker(game);
        var before = walker.Loyalty;
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (i, _) => i.TargetCreature is not null, (_, _) => null, tag: "prevent to creatures"));

        await Cast(game, game.Alice, 3, walker);
        await game.ResolveAsync();

        (walker.Loyalty, walker.MarkedDamage).Should().Be((before, 0));
    }

    [Fact]
    public async Task TransformedAjaniMadeACreature_TakesBothResultsOfOneShock()
    {
        const string ajani = "Ajani, Nacatl Pariah";
        var table = LiveTable.Create(new Seat(Hand: [ajani, "Lightning Bolt", "Shock"],
            Battlefield: ["Plains", "Plains", "Mountain", "Mountain"]), new Seat());
        using var facade = table.Facade;
        var walker = (Permanent)table.In(table.Alice, ZoneType.Hand, ajani);
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        table.TargetAnswer = _ => new ChooseTargetsCommand([shock.Zone == ZoneType.Stack
            ? walker.InstanceId : table.In(table.Alice, ZoneType.Battlefield, "Cat Warrior Token").InstanceId]);
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(e => { if (e.TargetCard == walker) hits.Add(e); });
        (int? Loyalty, int Marked)? after = null;
        table.Observe = _ =>
        {
            if (shock.Zone == ZoneType.Graveyard) after ??= (walker.GetEffectiveLoyalty(), walker.MarkedDamage);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(walker), () => LiveTable.Cast(bolt), () =>
        {
            walker.MdfcState!.IsBackFace.Should().BeTrue();
            walker.GetEffectiveLoyalty().Should().Be(3);
            Animate(walker);
            return LiveTable.Cast(shock);
        }));

        table.Problems.Should().BeEmpty();
        hits.Should().ContainSingle().Which.Amount.Should().Be(2);
        after.Should().Be(((int?)1, 2), "CR 712.6d, 120.3c, 120.3e");
    }

    [Fact]
    public async Task SavedGame_ReplaysOneBoltAndBothResults()
    {
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain", Walker]), new Seat());
            Animate((Permanent)table.In(table.Alice, ZoneType.Battlefield, Walker));
            return table;
        }

        var table = Position();
        using var game = table.Facade;
        var walker = (Planeswalker)table.In(table.Alice, ZoneType.Battlefield, Walker);
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        table.PreferTargets.Add(walker.InstanceId);
        var original = new List<DamageDealtEvent>();
        game.EventBus.Subscribe<DamageDealtEvent>(original.Add);
        GameSnapshot? checkpoint = null;
        table.Observe = prompt =>
        {
            if (checkpoint != null || bolt.Zone != ZoneType.Graveyard ||
                !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            (walker.Loyalty, walker.MarkedDamage).Should().Be((2, 3));
            checkpoint = game.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(bolt)));
        table.Problems.Should().BeEmpty();
        checkpoint.Should().NotBeNull();
        original.Should().ContainSingle().Which.Amount.Should().Be(3);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        var replayed = new List<DamageDealtEvent>();
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            onFacadeCreated: f => f.EventBus.Subscribe<DamageDealtEvent>(replayed.Add)).WaitAsync(HangGuard.Bound);
        var copy = restored.Alice.Zones.Battlefield.GetCards().OfType<Planeswalker>().Single();
        (copy.Loyalty, copy.MarkedDamage).Should().Be((2, 3));
        var hit = replayed.Should().ContainSingle().Which;
        hit.Amount.Should().Be(3);
        hit.TargetCard.Should().BeSameAs(copy);
        hit.SourceCard!.Name.Should().Be("Lightning Bolt");
    }
}
