using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Simultaneous hits, prevention, moved attachments, and other cards change which printed damage watchers fire.")]
public sealed class WatchedDamageCardsInAGameTests
{
    // CR 120.4b and 603.2c: the creature has one damage receipt and two damage dealers.
    [Theory]
    [InlineData(2, false, "Mortal Wound", "G")]
    [InlineData(3, true, "Mortal Wound", "G")]
    [InlineData(4, true, "Mortal Wound", "G")]
    [InlineData(2, true, "Mire Blight", "B")]
    [InlineData(4, false, "Mire Blight", "B")]
    [Validates("Mire Blight", 1), Validates("Mire Blight", 2)]
    [Validates("Mortal Wound", 1), Validates("Mortal Wound", 2)]
    [Validates("Repercussion", 1)]
    public async Task ACreatureHasOneReceiptOfTheDamageActuallyDealt(int seats, bool preventFirst, string aura, string mana)
    {
        using var game = Table.New(atLeast: seats);
        var defender = game.Players[^1];
        var victim = (Permanent)game.Place(defender, "Ancient Brontodon");
        var other = game.Place(defender, new Creature("Other recipient", "", 1, 9));
        var first = game.Place(game.Alice, new Creature("First source", "", 2, 2));
        var second = game.Place(game.Alice, new Creature("Second source", "", 3, 3));
        game.SetTurn(game.Alice);
        var wound = await CastAura(game, aura, mana, victim);
        await game.ResolveAsync();
        Assert.Same(victim, wound.AttachedTo);
        game.Place(game.Alice, "Repercussion");
        if (preventFirst)
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => ReferenceEquals(hit.Source, first), (_, _) => null));

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(victim, 2, first);
            DamageFunnel.Deal(victim, 3, second);
        }

        Assert.Equal(20, defender.LifeTotal);
        Assert.Equal(2, game.Services.Triggers.WaitingOrDelayed.Count());
        await game.ResolveAsync();
        Assert.Equal(preventFirst ? 17 : 15, defender.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
    }

    // CR 119.9, 603.2c and 702.15b. Armadillo Cloak's ruling gives the Aura's controller the life.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Armadillo Cloak", 1), Validates("Armadillo Cloak", 2), Validates("Armadillo Cloak", 3)]
    public async Task CloakTotalsOneSourceAndLifelinkPaysItsOwnController(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var defender = game.Players[^1];
        var dealer = (Permanent)game.Place(defender, "Centaur Courser");
        dealer.AddAbility(new KeywordAbility("Lifelink", source: dealer, controller: defender));
        var creature = game.Place(game.Alice, new Creature("Blocking creature", "", 1, 9));
        game.SetTurn(game.Alice);
        var cloak = await CastAura(game, "Armadillo Cloak", "1GW", dealer);
        await game.ResolveAsync();
        Assert.Same(dealer, cloak.AttachedTo);
        Assert.Equal(5, dealer.GetEffectivePower());
        Assert.Equal(5, dealer.GetEffectiveToughness());
        Assert.True(dealer.HasEffectiveKeyword("Trample"));

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(creature, 2, dealer, combat: true);
            DamageFunnel.Deal(game.Alice, 3, dealer, combat: true);
        }

        Assert.Equal(25, defender.LifeTotal);
        Assert.Equal(17, game.Alice.LifeTotal);
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(25, defender.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [Validates("Cryoshatter", 1), Validates("Cryoshatter", 2), Validates("Cryoshatter", 3)]
    public async Task CryoshatterDestroysItsHostAfterItTapsOrTakesDamage(int seats, bool tap)
    {
        using var game = Table.New(atLeast: seats);
        var opponent = game.Players[^1];
        var creature = (Permanent)game.Place(opponent, "Ancient Brontodon");
        var dealer = game.Place(opponent, new Creature("Unenchanted creature", "", 1, 9));
        game.SetTurn(game.Alice);
        var aura = await CastAura(game, "Cryoshatter", "U", creature);
        await game.ResolveAsync();
        Assert.Same(creature, aura.AttachedTo);
        Assert.Equal(4, creature.GetEffectivePower());

        if (tap) creature.Tap();
        else DamageFunnel.Deal(creature, 1, dealer);
        // The Edge of Eternities ruling preserves the named creature after the Aura moves.
        if (tap) aura.AttachTo(dealer);
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Equal(ZoneType.Battlefield, dealer.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("No Mercy", 1)]
    public async Task NoMercyDestroysOnlyTheCreatureThatActuallyHitYou(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var opponent = game.Players[^1];
        var survivor = game.Place(opponent, new Creature("Other creature", "", 2, 2));
        var attacker = game.Place(opponent, new Creature("Damage dealer", "", 1, 2));
        game.Place(game.Alice, "No Mercy");
        DamageFunnel.Deal(opponent, 1, survivor);
        DamageFunnel.Deal(game.Alice, 1, attacker);
        await game.ResolveAsync();
        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
        Assert.Equal(ZoneType.Battlefield, survivor.Zone);
    }

    [Theory]
    [InlineData("Spirit Link", "W", 2)]
    [InlineData("Spirit Link", "W", 4)]
    [InlineData("Vampiric Link", "B", 2)]
    [InlineData("Vampiric Link", "B", 4)]
    [InlineData("Soul Link", "1WB", 2)]
    [InlineData("Soul Link", "1WB", 4)]
    [Validates("Spirit Link", 1), Validates("Spirit Link", 2)]
    [Validates("Vampiric Link", 1), Validates("Vampiric Link", 2)]
    [Validates("Soul Link", 1), Validates("Soul Link", 2), Validates("Soul Link", 3)]
    public async Task AuraLifeGoesToItsController(string name, string mana, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var opponent = game.Players[^1];
        var host = (Permanent)game.Place(opponent, "Grizzly Bears");
        var other = game.Place(opponent, new Creature("Unenchanted creature", "", 3, 9));
        game.SetTurn(game.Alice);
        var aura = await CastAura(game, name, mana, host);
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);

        DamageFunnel.Deal(opponent, 2, host);
        DamageFunnel.Deal(host, 1, other);
        await game.ResolveAsync();
        Assert.Equal(name == "Soul Link" ? 23 : 22, game.Alice.LifeTotal);
        Assert.Equal(18, opponent.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Noble Purpose", 1)]
    [Validates("Tamanoa", 1)]
    public async Task CombatAndNoncreatureWatchersRecognizeDifferentSources(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var opponent = game.Players[^1];
        var dealer = game.Place(game.Alice, new Creature("Damage dealer", "", 2, 2));
        game.Place(game.Alice, "Noble Purpose");
        game.Place(game.Alice, "Tamanoa");
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", opponent);
        await game.ResolveAsync();
        Assert.Equal(23, game.Alice.LifeTotal);

        DamageFunnel.Deal(opponent, 1, dealer);
        DamageFunnel.Deal(opponent, 2, dealer, combat: true);
        await game.ResolveAsync();
        Assert.Equal(25, game.Alice.LifeTotal);
        Assert.Equal(14, opponent.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Dragonborn Champion", 1), Validates("Dragonborn Champion", 2)]
    public async Task FiveDamageMeansFiveFromOneSourceToOnePlayer(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var opponent = game.Players[^1];
        var champion = (Permanent)game.Place(game.Alice, "Dragonborn Champion");
        var other = game.Place(game.Alice, new Creature("Other damage source", "", 1, 2));
        Assert.True(champion.HasEffectiveKeyword("Trample"));
        var hand = game.Alice.Zones.Hand.Count;
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(opponent, 2, champion);
            DamageFunnel.Deal(opponent, 3, other);
        }
        await game.ResolveAsync();
        Assert.Equal(hand, game.Alice.Zones.Hand.Count);
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(opponent, 2, champion);
            DamageFunnel.Deal(opponent, 3, champion);
        }
        await game.ResolveAsync();
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Nested Ghoul", 1)]
    public async Task NestedGhoulMakesOneTokenPerLethalDamageSource(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var opponent = game.Players[^1];
        var ghoul = (Permanent)game.Place(game.Alice, "Nested Ghoul");
        var first = game.Place(opponent, new Creature("First dealer", "", 1, 2));
        var second = game.Place(opponent, new Creature("Second dealer", "", 1, 2));
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(ghoul, 1, first);
            DamageFunnel.Deal(ghoul, 1, second);
        }
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, ghoul.Zone);
        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal("Phyrexian Zombie Token", token.Name);
            Assert.Equal(2, token.GetEffectivePower());
            Assert.Equal(2, token.GetEffectiveToughness());
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Master of Barbs", 1), Validates("Master of Barbs", 2)]
    [Validates("Wildfire Elemental", 1)]
    public async Task OneOrMoreOpponentsIsOneEventRatherThanOnePerPlayer(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var master = (Permanent)game.Place(game.Alice, "Master of Barbs");
        game.Place(game.Alice, "Wildfire Elemental");
        var dealer = game.Place(game.Alice, new Creature("Damage dealer", "", 1, 2));
        var first = game.Bob;
        var last = game.Players[^1];
        game.SetTurn(game.Alice);
        Assert.True(master.HasEffectiveKeyword("Menace"));
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(first, 1, dealer);
            DamageFunnel.Deal(last, 1, dealer);
        }
        await game.ResolveAsync();
        Assert.Equal(game.Players.Count == 4 ? 4 : 3, dealer.GetEffectivePower());

        DamageFunnel.Deal(last, 1, dealer, combat: true);
        await game.ResolveAsync();
        await game.ResolveAsync();
        Assert.Equal(game.Players.Count == 4 ? 4 : 3, dealer.GetEffectivePower());
    }

    [Fact]
    public async Task FourDamageWatchersResolveAcrossTheTable()
    {
        using var game = Table.New(atLeast: 4);
        var fourth = game.Players[3];
        var dragon = (Permanent)game.Place(game.Alice, "Wrathful Red Dragon");
        var raptors = (Permanent)game.Place(game.Bob, "Wrathful Raptors");
        var host = (Permanent)game.Place(game.Carol, "Giant Spider");
        var vial = (Permanent)game.Place(game.Carol, "Angelheart Vial");
        var aura = (Permanent)game.Place(fourth, "Spiteful Shadows", ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, fourth,
            auraEntry: AuraEntry.AttachedTo(host));
        game.SetTurn(fourth);
        game.Script(game.Alice).QueueTargets([raptors]);
        game.Script(game.Bob).QueueTargets([host]);
        game.Script(game.Carol).QueueYesNo(true);
        var damage = game.Record<DamageDealtEvent>();

        await ScenarioKit.Cast(game, fourth, "Lightning Bolt", "R", dragon);
        await game.ResolveAsync();

        Assert.Equal(new Card[] { dragon, raptors, host }, damage.Skip(1).Select(hit => hit.SourceCard));
        Assert.All(damage, hit => Assert.Equal(3, hit.Amount));
        Assert.Equal(17, game.Carol.LifeTotal);
        Assert.Equal(3, vial.Counters.Count(CounterType.Charge));
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
    }

    [Fact]
    public void CombatForecastReadsTheVisibleWatcherAndTheAuraController()
    {
        using var game = Table.New(atLeast: 4);
        var attacker = game.Place(game.Alice, new Creature("Attacker", "", 3, 5));
        var defender = game.Players[^1];
        var blocker = game.Place(defender, new Creature("Blocker", "", 2, 5));
        Assert.Equal(0, DamageEventCombatRisk.ForBlock(game.Alice, attacker, blocker));

        var cloak = (Permanent)game.Place(defender, "Armadillo Cloak");
        cloak.AttachTo(attacker);
        Assert.Equal(0, DamageEventCombatRisk.OnOpenAttack(game.Alice, attacker, 3, defender));
        Assert.Equal(-3, DamageEventCombatRisk.OnOpenAttack(defender, attacker, 3, game.Alice));
        game.Place(defender, "Repercussion");
        Assert.Equal(2, DamageEventCombatRisk.ForHit(game.Alice, blocker, attacker, 2));
        game.Place(defender, "No Mercy");
        Assert.True(DamageEventCombatRisk.KeepsAttackerHome(game.Alice, attacker, [], [], defender));

        var wound = game.Place(game.Alice, "Mortal Wound", ZoneType.Hand);
        Assert.Equal(TargetPolarity.Harmful, TargetEffect.PermanentAuraPolarity(wound));
        Assert.Equal(TargetPolarity.Beneficial, TargetEffect.PermanentAuraPolarity(cloak));
    }

    [Theory]
    [InlineData("Death Pits of Rath")]
    [InlineData("Mortal Wound")]
    [InlineData("Frozen Solid")]
    [InlineData("Mire Blight")]
    [InlineData("Hot Soup")]
    public async Task ForecastOnlyDestroysTheDamagedCreatureAfterDamage(string name)
    {
        using var game = Table.New();
        var dealer = game.Place(game.Alice, new Creature("Small dealer", "", 1, 1));
        var recipient = game.Place(game.Bob, new Creature("Large recipient", "", 7, 7));
        var watcher = (Permanent)game.Place(game.Bob, name, ZoneType.Hand);
        if (watcher is Enchantment { IsAura: true })
            game.Services.Zones.MoveCard(watcher, ZoneType.Hand, ZoneType.Battlefield, game.Bob,
                auraEntry: AuraEntry.AttachedTo(recipient));
        else
        {
            game.Services.Zones.MoveCard(watcher, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
            if (name == "Hot Soup") watcher.AttachTo(recipient);
        }

        Assert.False(WatchedDamageValue.DestroysDamaged(dealer, recipient, 0));
        Assert.True(WatchedDamageValue.DestroysDamaged(dealer, recipient, 1));
        var shield = new LambdaReplacement<DamageIntent>((hit, _) => hit.Target == recipient, (_, _) => null);
        game.Services.Replacements.Register(shield);
        Assert.False(WatchedDamageValue.DestroysDamaged(dealer, recipient, 1));
        game.Services.Replacements.Unregister(shield);
        DamageFunnel.Deal(recipient, 1, dealer, combat: true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, recipient.Zone);
        Assert.Equal(ZoneType.Battlefield, dealer.Zone);
    }

    // CR 120.8 and 615.1. Forecasting a hit preserves any shield that would prevent it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForecastRespectsStandingAndSpendablePrevention(bool standing)
    {
        var fogBank = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName("Fog Bank")!);
        Assert.NotNull(fogBank.Card);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
            { ["Fog Bank"] = fogBank.Card.Definition });
        var dealer = game.Place(game.Alice, new Creature("Small dealer", "", 1, 5));
        var recipient = standing ? (Permanent)game.Place(game.Bob, "Fog Bank")
            : game.Place(game.Bob, new Creature("Shielded creature", "", 0, 5));
        var shield = new FiniteDamageShield(recipient, 1);
        if (!standing) game.Services.Replacements.Register(shield);
        game.Place(game.Bob, "Death Pits of Rath");

        Assert.Equal(0, StandingDamageForecast.Combat(dealer, recipient, recipient, 1, includeSpendable: true));
        Assert.False(WatchedDamageValue.DestroysDamaged(dealer, recipient, 1));
        var sequence = StandingDamageForecast.Preview(game.Alice, _ => false, includeSpendable: true);
        Assert.NotNull(sequence);
        Assert.Equal(0, sequence(dealer, recipient, 1, dealer, recipient).Amount);
        var second = sequence(dealer, recipient, 1, dealer, recipient);
        Assert.Equal(standing ? 0 : 1, second.Amount);
        if (!standing) Assert.Same(recipient, second.Target);
        Assert.Equal(1, shield.RemainingPool);
        Assert.Equal(0, DamageFunnel.Deal(recipient, 1, dealer, combat: true));
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, recipient.Zone);
        Assert.Equal(standing ? 1 : 0, shield.RemainingPool);
    }

    public static TheoryData<string, bool, bool, bool> BotAuras()
    {
        var data = new TheoryData<string, bool, bool, bool>();
        string[] hostile = ["Mortal Wound", "Frozen Solid", "Mire Blight", "Cryoshatter", "Sleep Magic", "Guilty Conscience",
            "Backfire", "Binding Agony", "Ragged Veins", "Spiteful Shadows", "Visions of Brutality"];
        string[] friendly = ["Armadillo Cloak", "Spirit Link", "Vampiric Link", "Spirit Loop", "Soul Link", "Druid's Call"];
        foreach (var client in new[] { false, true })
        {
            foreach (var name in hostile) data.Add(name, client, true, true);
            foreach (var name in friendly) data.Add(name, client, false, true);
            foreach (var name in new[] { "Spirit Link", "Vampiric Link" }) data.Add(name, client, true, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(BotAuras))]
    public async Task BothBotsCastWatchedAurasOnTheRightSide(string name, bool client, bool onEnemy, bool ownAttacker)
    {
        using var game = Table.New(atLeast: 4);
        var enemy = game.Players[^1];
        var threat = (Permanent)game.Place(enemy, "Colossal Dreadmaw");
        var smaller = (Permanent)game.Place(enemy, "Grizzly Bears");
        threat.ClearSummoningSickness();
        smaller.ClearSummoningSickness();
        if (ownAttacker) ((Permanent)game.Place(game.Alice, "Hill Giant")).ClearSummoningSickness();

        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        Assert.NotNull(card.Definition);
        game.AddMana(game.Alice, EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
            : new HeuristicBotAgent());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Same(onEnemy ? enemy : game.Alice, ((Permanent)card.AttachedTo!).Controller);
        if (!ownAttacker) Assert.Same(threat, card.AttachedTo);
    }

    [Theory]
    [InlineData("Wrathful Raptors", CardSubtype.Dinosaur)]
    [InlineData("Wrathful Red Dragon", CardSubtype.Dragon)]
    public async Task ExcludedDamageTargetsAreCheckedAgainAtResolution(string name, CardSubtype excluded)
    {
        using var game = Table.New();
        var watcher = (Permanent)game.Place(game.Alice, name);
        var dealer = game.Place(game.Bob, new Creature("Damage dealer", "", 1, 4));
        var target = game.Place(game.Bob, new Creature("Prospective target", "", 1, 5));
        var changeling = game.Place(game.Bob, "Universal Automaton");
        game.Script(game.Alice).QueueTargets([target]);
        DamageFunnel.Deal(watcher, 2, dealer);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(game.Alice));
        var prompt = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(target, prompt.LegalCandidates);
        Assert.Contains(game.Bob, prompt.LegalCandidates);
        Assert.DoesNotContain(changeling, prompt.LegalCandidates);
        game.Services.Effects.Register(TypeEffects.AddSubtype(target, excluded));
        await game.ResolveAsync();
        Assert.Equal(0, target.MarkedDamage);
    }

    private static async Task<Permanent> CastAura(TestGame game, string name, string mana, Permanent host)
    {
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, aura, host), string.Join(", ", game.Script(game.Alice).ActionsReversed));
        return aura;
    }
}
