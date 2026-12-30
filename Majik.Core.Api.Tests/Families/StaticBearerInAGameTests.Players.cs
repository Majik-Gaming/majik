using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticBearerInAGameTests
{
    [Theory]
    [InlineData("Predator's Gambit", "Intimidate", false)]
    [InlineData("Favorable Destiny", "Shroud", true)]
    public void ItsControllerIsTheBearersController(string name, string keyword, bool whenAnother)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{W}", 3, 5));
        game.Place(game.Alice, new Creature("Alices", "{1}", 1, 1));
        var aura = Enchant(game, name, bearer);
        bool Has() => bearer.HasEffectiveKeyword(keyword);
        Has().Should().Be(!whenAnother, "Bob controls only the bearer");
        // A noncreature of Bob's becomes a creature: another creature.
        var stone = (Permanent)game.Place(game.Bob, "Mind Stone");
        Has().Should().Be(!whenAnother);
        var animated = TypeEffects.AddType(stone, CardType.Creature);
        game.Services.Effects.Register(animated);
        Has().Should().Be(whenAnother);
        PhaseGroups.Apply([stone], []);
        Has().Should().Be(!whenAnother, "a phased-out creature isn't controlled");
        PhaseGroups.Apply([], [stone]);
        Has().Should().Be(whenAnother);
        game.Services.Effects.Unregister(animated);
        Has().Should().Be(!whenAnother);
        var toAlice = ControlEffects.Gain(bearer, game.Alice);
        game.Services.Effects.Register(toAlice);
        Has().Should().Be(whenAnother, "Alice controls another creature");
        game.Services.Effects.Unregister(toAlice);
        var toCarol = ControlEffects.Gain(bearer, game.Carol);
        game.Services.Effects.Register(toCarol);
        Has().Should().Be(!whenAnother, "Carol controls nothing else");
        game.Services.Effects.Register(ControlEffects.Gain(aura, game.Bob));
        game.Place(game.Bob, new Creature("Bobs", "{1}", 1, 1));
        Has().Should().Be(!whenAnother, "the Aura's controller isn't asked");
        game.Place(game.Carol, new Creature("Carols", "{1}", 1, 1));
        Has().Should().Be(whenAnother);
        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        game.CheckStateBasedActions();
        bearer.HasLeftTheGame.Should().BeTrue("its owner left (800.4a)");
        aura.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public void TwoFacesOfDivinitySeeEachOther()
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{W}", 3, 5));
        var first = Enchant(game, "Face of Divinity", bearer);
        bearer.HasEffectiveKeyword("Lifelink").Should().BeFalse();
        var second = Enchant(game, "Face of Divinity", bearer);
        bearer.HasEffectiveKeyword("Lifelink").Should().BeTrue();
        bearer.HasEffectiveKeyword("First strike").Should().BeTrue();
        bearer.GetEffectivePower().Should().Be(7);
        PhaseGroups.Apply([second], []);
        bearer.HasEffectiveKeyword("Lifelink").Should().BeFalse();
        bearer.GetEffectivePower().Should().Be(5);
        PhaseGroups.Apply([], [second]);
        bearer.HasEffectiveKeyword("Lifelink").Should().BeTrue();
        PhaseGroups.Apply([bearer], []);
        PhaseGroups.Apply([], [bearer]);
        bearer.HasEffectiveKeyword("Lifelink").Should().BeTrue();
        game.Leave(first, ZoneType.Graveyard);
        bearer.HasEffectiveKeyword("Lifelink").Should().BeFalse();
        var loses = TypeEffects.NotACreature(bearer);
        game.Services.Effects.Register(loses);
        game.CheckStateBasedActions();
        second.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Bride's Gown", "Groom's Finery")]
    [InlineData("Groom's Finery", "Bride's Gown")]
    public void GownAndFineryAskWhereTheOtherOneIsAttached(string one, string other)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var a = game.Place(game.Alice, new Creature("A", "{W}", 3, 5));
        var b = game.Place(game.Alice, new Creature("B", "{W}", 3, 5));
        var foe = game.Place(game.Bob, new Creature("Foe", "{W}", 3, 5));
        string Key(string n) => n == "Bride's Gown" ? "First strike" : "Deathtouch";
        var first = Build(game, one); first.AttachTo(a);
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((5, 5));
        var second = Build(game, other);
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((5, 5), "the other is attached to nothing");
        second.AttachTo(a);
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((7, 9));
        a.HasEffectiveKeyword(Key(one)).Should().BeTrue();
        a.HasEffectiveKeyword(Key(other)).Should().BeTrue();
        second.AttachTo(b);
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((5, 7));
        (b.GetEffectivePower(), b.GetEffectiveToughness()).Should().Be((5, 7));
        second.AttachTo(foe);
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((5, 5), "the other is on an opponent's creature");
        (foe.GetEffectivePower(), foe.GetEffectiveToughness()).Should().Be((5, 7), "the first is still on a creature of Alice's");
        // Control of the second passes to Bob: his "you" doesn't control a.
        var lent = ControlEffects.Gain(second, game.Bob);
        game.Services.Effects.Register(lent);
        (foe.GetEffectivePower(), foe.GetEffectiveToughness()).Should().Be((5, 5));
        game.Services.Effects.Unregister(lent);
        // Bob's own copy on his creature does nothing for Alice; on Alice's creature it does (no controller named).
        var token = TokenFactory.CreateCopies(second, game.Bob, 1, game.Services.Zones).Single();
        token.AttachTo(foe);
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((5, 5));
        token.AttachTo(b);
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((5, 7), "a token with the name on Alice's creature");
        game.Services.Effects.Register(TypeEffects.NotACreature(b));
        (a.GetEffectivePower(), a.GetEffectiveToughness()).Should().Be((5, 5), "b isn't a creature any more");
    }

    [Theory]
    [InlineData("Gift of Fangs", CardSubtype.Vampire)]
    [InlineData("Clutch of Undeath", CardSubtype.Zombie)]
    [InlineData("Sea Legs", CardSubtype.Pirate)]
    public void ADamagedBearerDiesWhenTheOtherArmTakesOver(string name, CardSubtype type)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{B}", 2, 2, subtypes: [type]));
        var aura = Enchant(game, name, bearer);
        DamageFunnel.Deal(bearer, 3, aura, events: game.Services.EventBus);
        game.CheckStateBasedActions();
        bearer.IsPresentOnBattlefield.Should().BeTrue();
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(bearer));
        game.CheckStateBasedActions();
        bearer.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public void EveryArmGoesWithTheAbilityAndMovesWithTheEquipment()
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var a = game.Place(game.Alice, new Creature("A", "{R}", 3, 5, supertypes: [CardSupertype.Legendary]));
        var b = game.Place(game.Alice, new Creature("B", "{R}", 3, 5));
        var maul = Build(game, "Tenza, Godo's Maul"); maul.AttachTo(a);
        a.GetEffectivePower().Should().Be(6);
        var mute = new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.Source,
            new LayerPart.Abilities(new AbilityChange.RemoveAllAbilities())), Layer.Abilities, maul);
        game.Services.Effects.Register(mute);
        a.GetEffectivePower().Should().Be(3);
        a.HasEffectiveKeyword("Trample").Should().BeFalse();
        game.Services.Effects.Unregister(mute);
        a.GetEffectivePower().Should().Be(6);
        a.HasEffectiveKeyword("Trample").Should().BeTrue();
        // The bearer loses all abilities later: the size stays, the keyword goes; a new attachment is later again (613.7e).
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(a));
        a.HasEffectiveKeyword("Trample").Should().BeFalse();
        a.GetEffectivePower().Should().Be(6);
        maul.AttachTo(b);
        a.GetEffectivePower().Should().Be(3);
        b.GetEffectivePower().Should().Be(4);
        b.HasEffectiveKeyword("Trample").Should().BeTrue();
        maul.AttachTo(a);
        a.GetEffectivePower().Should().Be(6);
        a.HasEffectiveKeyword("Trample").Should().BeTrue("the Equipment got a new timestamp when it moved");
        game.Leave(maul, ZoneType.Graveyard);
        a.GetEffectivePower().Should().Be(3);
        a.HasEffectiveKeyword("Trample").Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloakAsksForAnUntappedBearerWhenTheSpellResolves(bool endsUntapped)
    {
        using var game = Table(4);
        var bearer = game.Place(game.Alice, new Creature("Bearer", "{U}", 3, 3));
        using var scope = game.Game.EnterScope();
        Enchant(game, "Spectral Cloak", bearer);
        bearer.Tap();
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, bearer)).Should().BeTrue();
        if (endsUntapped) bearer.Untap();
        await game.ResolveAsync();
        bearer.IsPresentOnBattlefield.Should().Be(endsUntapped);
    }

    [Fact]
    public async Task HelmStopsAnOpponentsSpellOnceItsBearerIsLegendaryAgain()
    {
        using var game = Table(4);
        var bearer = game.Place(game.Alice, new Creature("Bearer", "{U}", 3, 1, supertypes: [CardSupertype.Legendary]));
        using var scope = game.Game.EnterScope();
        Build(game, "Champion's Helm").AttachTo(bearer);
        game.SetTurn(game.Bob);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        var plain = TypeEffects.RemoveSupertype(bearer, CardSupertype.Legendary);
        game.Services.Effects.Register(plain);
        (await game.CastAsync(game.Bob, bolt, bearer)).Should().BeTrue();
        game.Services.Effects.Unregister(plain);
        await game.ResolveAsync();
        bearer.IsPresentOnBattlefield.Should().BeTrue("the target has hexproof again");
        bearer.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task GiftOfWrathLeavesItsSpiritToItsLastController()
    {
        using var game = Table(4);
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{U}", 3, 3));
        using var scope = game.Game.EnterScope();
        var aura = Enchant(game, "Gift of Wrath", bearer);
        var copy = TokenFactory.CreateCopies(aura, game.Alice, 1, game.Services.Zones, auraEntry: AuraEntry.AttachedTo(bearer)).Single();
        bearer.GetEffectivePower().Should().Be(7);
        game.Services.Effects.Register(ControlEffects.Gain(aura, game.Carol));
        game.Leave(aura, ZoneType.Hand);
        await game.ResolveAsync();
        List<Permanent> Spirits(Players.Player p) => p.Zones.Battlefield.CardsView.OfType<Permanent>().Where(c => c.Name.Contains("Spirit")).ToList();
        Spirits(game.Carol).Should().ContainSingle();
        Spirits(game.Alice).Should().BeEmpty();
        game.Leave(copy, ZoneType.Graveyard);
        await game.ResolveAsync();
        Spirits(game.Alice).Should().ContainSingle().Which.HasEffectiveKeyword("Menace").Should().BeTrue();
        Spirits(game.Carol).Should().ContainSingle();
    }

    [Theory]
    [InlineData("Kamahl's Desire", 6, 3, false)]
    [InlineData("Kamahl's Desire", 7, 6, false)]
    [InlineData("Aboshan's Desire", 6, 3, false)]
    [InlineData("Aboshan's Desire", 7, 3, true)]
    public void ThresholdCountsTheGraveyardOfTheAurasController(string name, int cards, int power, bool shroud)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{1}", 3, 5));
        for (var i = 0; i < 8; i++) game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Enchant(game, name, bearer);
        bearer.GetEffectivePower().Should().Be(power);
        bearer.HasEffectiveKeyword("Shroud").Should().Be(shroud);
    }

    [Fact]
    public void DeliriumCountsFourCardTypes()
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{1}", 3, 5));
        Enchant(game, "Strange Augmentation", bearer);
        foreach (var card in new[] { "Forest", "Lightning Bolt", "Mind Stone" }) game.Place(game.Alice, card, ZoneType.Graveyard);
        bearer.GetEffectivePower().Should().Be(4);
        game.Place(game.Alice, "Holy Strength", ZoneType.Graveyard);
        bearer.GetEffectivePower().Should().Be(6);
    }

    [Theory]
    [InlineData("Tahngarth's Rage", 3)]
    [InlineData("Predator's Gambit", 2)]
    [InlineData("Bride's Gown", 2)]
    public void OneForecastAnswersEverySetOfAttackers(string name, int passes)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var attackers = Enumerable.Range(0, 6).Select(_ => game.Place(game.Alice, new Creature("Attacker", "{G}", 3, 5))).ToArray();
        Build(game, "Quick-Draw Katana").AttachTo(attackers[1]);
        if (name == "Bride's Gown") Build(game, name).AttachTo(attackers[0]);
        else Enchant(game, name, attackers[0]);
        game.SetTurn(game.Bob);
        var forecast = StaticCombatPolicy.For(game.Alice, forecastAttack: true)!;
        for (var set = 1; set < 1 << attackers.Length; set++)
            forecast.After([.. attackers.Where((_, i) => (set >> i & 1) != 0)]).Damage(attackers[1]).Should().Be(5);
        forecast.Passes.Should().BeLessThanOrEqualTo(passes);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheForecastOfAnAttackIsTheDamageOfTheRealCombat(int seats)
    {
        using var game = Table(seats);
        var attacker = game.Place(game.Alice, new Creature("Attacker", "{1}", 3, 5));
        var wrong = game.Place(game.Alice, new Creature("Red", "{R}", 3, 5));
        game.Place(game.Alice, "Mountain", ZoneType.Library);
        using var scope = game.Game.EnterScope();
        Build(game, "Quick-Draw Katana").AttachTo(attacker);
        Build(game, "Bride's Gown").AttachTo(wrong);
        attacker.ClearSummoningSickness();
        wrong.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        var expected = StaticCombatPolicy.For(game.Alice, forecastAttack: true)!.After([attacker, wrong]);
        var (first, second) = (expected.Damage(attacker), expected.Damage(wrong));

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob), new(wrong, game.Bob)]));
        var damage = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);

        damage.Should().HaveCount(2);
        damage.Single(hit => hit.SourceCard == attacker).Should().Match<CombatDamageDealtEvent>(hit => hit.Amount == first && hit.IsFirstStrike);
        damage.Single(hit => hit.SourceCard == wrong).Amount.Should().Be(second);
        first.Should().Be(5);
        second.Should().Be(5);
    }

    // CR 601.2h, 611.3a: a permanent that leaves to pay a cost can end the condition of a bonus.
    [Theory]
    [InlineData("Black Scarab", true)]
    [InlineData("Predator's Gambit", false)]
    [InlineData("Abzan Runemark", false)]
    [InlineData("Face of Divinity", false)]
    [InlineData("Groom's Finery", true)]
    public void APaymentKnowsThatACardThatLeavesCanEndTheBonus(string name, bool size)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var bearer = game.Place(game.Alice, new Creature("Bearer", "{W}", 3, 5));
        var black = game.Place(game.Alice, new Creature("Black", "{B}", 3, 5));
        Permanent leaves = black;
        if (name == "Black Scarab") leaves = game.Place(game.Bob, new Creature("Foe", "{B}", 3, 5));
        if (name == "Face of Divinity") leaves = Enchant(game, "Holy Strength", bearer);
        if (name == "Groom's Finery")
        {
            var gown = Build(game, "Bride's Gown");
            gown.AttachTo(black);
            leaves = gown;
            Build(game, name).AttachTo(bearer);
        }
        else Enchant(game, name, bearer);

        var reads = size ? PaymentCharacteristicStability.PowerAndToughness : CharacteristicSet.Abilities;
        const PaymentReadInputs tapping = PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana;
        PaymentCharacteristicStability.IsFixed(game.Alice, reads, tapping).Should().BeTrue();
        PaymentCharacteristicStability.IsFixed(game.Alice, reads, tapping, departures: new HashSet<ICard> { leaves }).Should().BeFalse();
    }

    [Theory]
    [InlineData("Equipped creature gets +1/+1 as long as it's a Human you control.")]
    [InlineData("As long as equipped creature is a Human or an Angel you control, it has vigilance.")]
    [InlineData("As long as equipped creature has flying, it gets +1/+1.")]
    [InlineData("As long as equipped creature's power is 4 or greater, it has trample.")]
    [InlineData("Equipped creature has first strike as long as it's blocking or blocked by a Goblin or Orc.")]
    [InlineData("Equipped creature gets +1/+0. It gets +3/+1 instead as long as an opponent controls a black permanent.")]
    [InlineData("Equipped creature gets +2/+2 as long as it's legendary. Otherwise, it gets +1/+1. Otherwise, it gets +0/+1.")]
    [InlineData("Equipped creature gets +2/+2. Otherwise, it gets +1/+1.")]
    [InlineData("Equipped creature gets +2/+2 as long as another Equipment is attached to it.")]
    [InlineData("As long as another Aura is attached to equipped creature and hums, it gets +1/+1.")]
    [InlineData("Equipped creature has flying as long as its controller controls another creature you don't.")]
    [InlineData("Equipped creature gets +1/+1 as long as you control an artifact named Hum.")]
    [InlineData("Equipped creature gets +1/+1 as long as an Equipment named Hum is attached to a creature.")]
    [InlineData("Equipped creature gets +1/+1 during your turn and hums.")]
    [InlineData("Equipped creature gets +1/+1 as long as it's snow.")]
    [InlineData("Equipped creature gets +1/+1 as long as it's a creature with flying.")]
    [InlineData("Equipped creature gets +1/+1 as long as you control a creature with flying.")]
    [InlineData("Equipped creature gets +1/+1 as long as you control a creature with power 4 or greater.")]
    public void ALineOfOneMoreWordStaysUnread(string words)
    {
        var row = new CardEntity { Name = "Renamed Fixture", TypeLine = "Artifact — Equipment", OracleText = words };
        new StaticBonusFamily().Read(row, words).Should().BeNull();
    }
}
