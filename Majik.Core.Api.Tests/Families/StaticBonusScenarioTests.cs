using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.StaticBonusProofTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cases where a static bonus on the card's host can go wrong (#5940, #3842 cases 1 to 9), each a real game with printed
/// cards built from the family's definitions: a keyword that changes what a game does with the creature (haste: CR 302.6,
/// 702.10; hexproof and shroud: CR 702.11, 608.2b; deathtouch and lifelink: CR 702.2, 702.15), the layers (CR 613.1f, 613.4c,
/// 613.6, 613.7e, 613.8a), the card and its host leaving or changing (CR 400.7, 611.3b, 704.5f, 704.5g, 704.5m, 704.5n),
/// control (CR 109.5, 113.8) and copies (CR 707.2).
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticBonusScenarioTests
{
    private const string Mastodon = StaticBonusLinesInAGameTests.Host;   // 3/5
    private const string Bears = "Grizzly Bears";                        // 2/2

    private static TestGame NewGame() => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));

    private static TestGame ThreeSeats() =>
        new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library), carol: new(Deck: ScenarioKit.Library));

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static CombatPlan Attack(object defender, params Permanent[] attackers) =>
        new(attackers.Select(a => new AttackerDeclaration(a, defender)).ToList());

    private static string Mana(string name) => KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);

    /// <summary>Through the Equipment's own equip ability, paid (CR 702.6a).</summary>
    private static async Task Equip(TestGame game, Player player, Permanent equipment, Permanent host)
    {
        var equip = equipment.Abilities.OfType<EquipActivatedAbility>().Should().ContainSingle().Subject;
        KeywordLines.Give(game, player, equip.EquipCost.ToString());
        (await game.ActivateAsync(player, equip, host)).Should().BeTrue($"{equipment.Name} is equipped");
        await game.ResolveAsync();
        equipment.AttachedTo.Should().BeSameAs(host);
    }

    /// <summary>
    /// The pool has no Aura that is playable and has the line yet: an Aura spell is cast only once its "Enchant creature" line
    /// is proved (#4895), and that is that family's work. This is the Aura the family defines for the line, as the generator
    /// would write it, built by the one path and put on <paramref name="host"/> as the per-card game puts an Aura (CR 303.4f).
    /// </summary>
    private static Permanent BuiltAura(TestGame game, Player player, string parameters, Permanent host)
    {
        var definition = CardDefinition.Enchantment("Fixture Charm", "{1}").WithSubtypes(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        foreach (var ability in new StaticBonusFamily().Define(new LineReading("static-bonus", parameters))!) definition.WithAbility(ability);
        var aura = game.Place(player, (Permanent)DefinitionBuild.Build(definition.Build(), player));
        using (game.Game.EnterScope()) aura.AttachTo(host);
        game.CheckStateBasedActions();
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    /// <summary>A pool Aura of a factory, put on the battlefield attached, with what its entry triggered withdrawn.</summary>
    private static Permanent PutAura(TestGame game, Player player, string name, Permanent host)
    {
        var aura = (Permanent)game.Place(player, name, ZoneType.Hand);
        var triggers = game.Services.Triggers;
        var mark = triggers.PendingCount;
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, player, auraEntry: AuraEntry.AttachedTo(host));
        triggers.Withdraw(triggers.QueuedSince(mark));
        game.CheckStateBasedActions();
        aura.Zone.Should().Be(ZoneType.Battlefield);
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    private static async Task Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        await ScenarioKit.Cast(game, player, name, mana, targets);
        await game.ResolveAsync();
    }

    private static void Stats(Permanent creature, int power, int toughness) =>
        StaticBonusProof.Stats(creature).Should().Be((power, toughness), $"{creature.Name} is {power}/{toughness}");

    private static void Has(Permanent creature, params string[] keywords) =>
        StaticBonusProof.Keywords(creature).Should().Equal(keywords.Order(StringComparer.Ordinal));

    // ── Haste (CR 302.6, 702.10) ─────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwiftfootBoots_ACreatureThatCameThisTurn_AttacksOnlyWhileItIsEquipped(bool equipped)
    {
        using var game = NewGame();
        var cast = game.Place(game.Alice, Bears, ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        var bears = (Permanent)cast;
        bears.HasSummoningSickness.Should().BeTrue("it came this turn");
        var boots = Put(game, game.Alice, "Swiftfoot Boots");
        if (equipped) await Equip(game, game.Alice, boots, bears);
        game.Script(game.Alice).QueueAttackers(Attack(game.Bob, bears));
        var life = game.Bob.LifeTotal;

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        game.Bob.LifeTotal.Should().Be(equipped ? life - 2 : life, equipped
            ? "haste lets it attack the turn it came (CR 702.10b)" : "a creature that came this turn cannot attack (CR 302.6)");
    }

    // ── Hexproof and shroud (CR 702.11, 608.2b) ──────────────────────────

    [Fact]
    [ExpectsContainedFault] // the opponent's bot answers with the illegal target; the engine refuses it and falls back
    public async Task SwiftfootBoots_AnOpponentsSpellCannotTargetTheCreature_YoursCan()
    {
        using var game = NewGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var boots = Put(game, game.Alice, "Swiftfoot Boots");
        await Equip(game, game.Alice, boots, mastodon);
        Has(mastodon, "haste", "hexproof");

        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, mastodon)).Should().BeFalse("an opponent's spell cannot target a hexproof creature (CR 702.11b)");
        await Cast(game, game.Alice, "Lightning Bolt", "R", mastodon);

        mastodon.MarkedDamage.Should().Be(3, "its controller can target it");
    }

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = StaticBonusProofTests.Keywords)]
    public async Task AnAuraOfShroudArrivingInResponse_MakesTheOpponentsSpellFizzle()
    {
        using var game = NewGame();
        var bears = Put(game, game.Alice, Bears);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", bears);
        var cloak = BuiltAura(game, game.Alice, "enchanted shroud", bears);   // as an Aura with flash would arrive: Bolt is still on the stack

        await game.ResolveAsync();

        cloak.AttachedTo.Should().BeSameAs(bears);
        Has(bears, "shroud");
        bears.Zone.Should().Be(ZoneType.Battlefield, "the shroud arrived before Bolt resolved: its target is illegal (CR 608.2b)");
        bears.MarkedDamage.Should().Be(0);
    }

    // ── Deathtouch and lifelink (CR 702.2, 702.15) ───────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BasiliskCollar_OneDamageKillsABlocker_AndGainsTheLife(bool blocked)
    {
        using var game = NewGame();
        var elves = Put(game, game.Alice, "Llanowar Elves"); // 1/1
        elves.ClearSummoningSickness();
        var wall = Put(game, game.Bob, Mastodon);            // 3/5
        var collar = Put(game, game.Alice, "Basilisk Collar");
        await Equip(game, game.Alice, collar, elves);
        game.Script(game.Alice).QueueAttackers(Attack(game.Bob, elves));
        if (blocked) game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(wall, elves)]));
        var (mine, theirs) = (game.Alice.LifeTotal, game.Bob.LifeTotal);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        game.Alice.LifeTotal.Should().Be(mine + 1, "lifelink: the damage one dealt (CR 702.15b)");
        if (blocked)
        {
            wall.Zone.Should().Be(ZoneType.Graveyard, "1 damage from a deathtouch source is lethal (CR 702.2b, 704.5h)");
            game.Bob.LifeTotal.Should().Be(theirs);
        }
        else game.Bob.LifeTotal.Should().Be(theirs - 1);
    }

    // ── Layers (CR 613) ──────────────────────────────────────────────────

    [Fact]
    public async Task TheHostLosesAllAbilities_TheOlderKeywordsGo_TheBonusStays_AttachingAgainGivesBoth()
    {
        using var game = NewGame();
        var bears = Put(game, game.Alice, Bears);
        var other = Put(game, game.Alice, Bears);
        var hammer = Put(game, game.Alice, "Loxodon Warhammer");
        await Equip(game, game.Alice, hammer, bears);
        Stats(bears, 5, 2);
        Has(bears, "lifelink", "trample");

        game.Script(game.Bob).QueueTargets([bears]);
        await game.EnterAsync(game.Bob, "Merfolk Trickster");
        await game.ResolveAsync();

        Stats(bears, 5, 2);
        Has(bears);
        await Equip(game, game.Alice, hammer, other);
        Stats(bears, 2, 2);
        await Equip(game, game.Alice, hammer, bears);
        Stats(bears, 5, 2);
        Has(bears, "lifelink", "trample");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheEquipmentLosesAllAbilities_NeitherPartApplies_WhicheverIsOlder(bool silenceFirst)
    {
        using var game = NewGame();
        var bears = Put(game, game.Alice, Bears);
        var source = Put(game, game.Bob, Bears);
        var silence = AbilityEffects.PermanentsLoseAll(source, ObjectFilter.Is(CardType.Artifact));
        if (silenceFirst) using (game.Game.EnterScope()) game.Services.Effects.Register(silence);
        var hammer = Put(game, game.Alice, "Loxodon Warhammer");
        using (game.Game.EnterScope()) hammer.AttachTo(bears);   // its equip ability is one of the silenced abilities
        game.CheckStateBasedActions();
        if (!silenceFirst) using (game.Game.EnterScope()) game.Services.Effects.Register(silence);

        Stats(bears, 2, 2);
        Has(bears);
        using (game.Game.EnterScope()) game.Services.Effects.Unregister(silence);
        Stats(bears, 5, 2);
        Has(bears, "lifelink", "trample");
    }

    // ── The card leaves, or its host changes (CR 400.7, 611.3b, 704.5) ───

    [Theory]
    [InlineData("Dead Weight", Lowers)]
    [InlineData("Basilisk Collar", StaticBonusProofTests.Keywords)]
    [InlineData("Loxodon Warhammer", Both)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Lowers)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = StaticBonusProofTests.Keywords)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Both)]
    public async Task TheCardIsDestroyed_ItsEffectEndsAtOnce(string name, string partition)
    {
        using var game = NewGame();
        var parts = StaticBonusFamily.Parse(FamilyRegistry.LineFamily("static-bonus").LinesOf(name).Single().Parameters)!;
        StaticBonusFamily.PartitionOf(FamilyRegistry.LineFamily("static-bonus").LinesOf(name).Single().Reading).Should().Be(partition);
        var (power, toughness) = parts.Change ?? (0, 0);
        var host = Put(game, game.Alice, Mastodon);
        var card = parts.Equipment
            ? await EquipNew(game, name, host)
            : PutAura(game, game.Alice, name, host);
        StaticBonusProofGame(host, 3 + power, 5 + toughness, parts);

        if (parts.Equipment) await Cast(game, game.Bob, "Shatter", "1R", card);
        else await Cast(game, game.Bob, "Disenchant", "1W", card);

        card.Zone.Should().Be(ZoneType.Graveyard);
        StaticBonusProofGame(host, 3, 5, null);
    }

    /// <summary>The partition of a change alone has no Aura in the pool that is playable yet (#4895): the one the family defines.</summary>
    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Pt)]
    public async Task AnAuraOfAChange_IsDestroyed_ItsEffectEndsAtOnce()
    {
        using var game = NewGame();
        var host = Put(game, game.Alice, Mastodon);
        var aura = BuiltAura(game, game.Alice, "enchanted +2/+2", host);
        StaticBonusProofGame(host, 5, 7, null);

        await Cast(game, game.Bob, "Disenchant", "1W", aura);

        aura.Zone.Should().Be(ZoneType.Graveyard);
        StaticBonusProofGame(host, 3, 5, null);
    }

    private static async Task<Permanent> EquipNew(TestGame game, string name, Permanent host)
    {
        var equipment = Put(game, game.Alice, name);
        await Equip(game, game.Alice, equipment, host);
        return equipment;
    }

    private static void StaticBonusProofGame(Permanent host, int power, int toughness, StaticBonusFamily.Parts? keywords)
    {
        Stats(host, power, toughness);
        Has(host, [.. keywords?.Keywords.Select(k => k.ToLowerInvariant()) ?? []]);
    }

    [Fact]
    public async Task TwoEquipmentsOnOneHost_EachEndsWithItsOwnCard()
    {
        using var game = NewGame();
        var bears = Put(game, game.Alice, Bears);
        var hammer = Put(game, game.Alice, "Loxodon Warhammer");
        var collar = Put(game, game.Alice, "Basilisk Collar");
        await Equip(game, game.Alice, hammer, bears);
        await Equip(game, game.Alice, collar, bears);
        await Cast(game, game.Bob, "Shatter", "1R", collar);
        Has(bears, "lifelink", "trample");

        await Cast(game, game.Bob, "Shatter", "1R", hammer);

        Has(bears);
        Stats(bears, 2, 2);
    }

    [Fact]
    public async Task TheEquipmentIsBounced_ItComesBackAsANewObjectThatGivesNothingUntilEquipped()
    {
        using var game = NewGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var collar = Put(game, game.Alice, "Basilisk Collar");
        await Equip(game, game.Alice, collar, mastodon);

        await Cast(game, game.Alice, "Boomerang", "UU", collar);
        collar.Zone.Should().Be(ZoneType.Hand);
        Has(mastodon);
        game.AddMana(game.Alice, "1");
        (await game.CastAsync(game.Alice, collar)).Should().BeTrue();
        await game.ResolveAsync();

        collar.AttachedTo.Should().BeNull("a new object (CR 400.7)");
        Has(mastodon);
        await Equip(game, game.Alice, collar, mastodon);
        Has(mastodon, "deathtouch", "lifelink");
    }

    [Fact]
    public async Task TheHostStopsBeingACreature_TheEquipmentUnattachesAndNothingApplies()
    {
        using var game = NewGame();
        var vault = Put(game, game.Alice, "Mutavault");
        var hammer = Put(game, game.Alice, "Loxodon Warhammer");
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, vault.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        await Equip(game, game.Alice, hammer, vault);
        Stats(vault, 5, 2);
        Has(vault, "lifelink", "trample");

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        hammer.Zone.Should().Be(ZoneType.Battlefield);
        hammer.AttachedTo.Should().BeNull("a land that is no creature cannot be equipped (CR 301.5c, 704.5n)");
        Has(vault);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAuraThatTakesToughness_KillsAnUndamagedCreature_AndOneThatDamageHadLeftAlive(bool damaged)
    {
        using var game = NewGame();
        var creature = Put(game, game.Bob, damaged ? "Hill Giant" : Bears);
        if (damaged) await Cast(game, game.Alice, "Shock", "R", creature);
        creature.Zone.Should().Be(ZoneType.Battlefield);

        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Dead Weight", Mana("Dead Weight"), creature);
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Graveyard, damaged
            ? "a 1/1 with 2 damage is destroyed (CR 704.5g)" : "a 0/0 is put into its owner's graveyard (CR 704.5f)");
        aura.Zone.Should().Be(ZoneType.Graveyard, "an Aura attached to nothing is put into its owner's graveyard (CR 704.5m)");
    }

    // ── Control (CR 109.5, 113.8) ────────────────────────────────────────

    [Fact]
    public async Task YourAuraWithLifelinkOnAnOpponentsCreature_TheyGainTheLife()
    {
        using var game = NewGame();
        var theirs = Put(game, game.Bob, Bears);
        theirs.ClearSummoningSickness();
        var yours = Put(game, game.Alice, Mastodon);
        var aura = BuiltAura(game, game.Alice, "enchanted lifelink", theirs);
        aura.Controller.Should().Be(game.Alice);
        game.Script(game.Bob).QueueAttackers(Attack(game.Alice, theirs));
        var (mine, bobs) = (game.Alice.LifeTotal, game.Bob.LifeTotal);
        game.SetTurn(game.Bob);

        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 2);

        game.Bob.LifeTotal.Should().Be(bobs + 2, "the creature's controller gains the life: they control the creature that deals the damage (CR 702.15b)");
        game.Alice.LifeTotal.Should().Be(mine - 2);
        yours.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Copies (CR 707.2) ────────────────────────────────────────────────

    [Fact]
    public async Task TheHostIsCopied_AndTheEquipmentIsCopiedUnattached_NeitherCopyHasOrGivesAnything()
    {
        using var game = NewGame();
        var mastodon = Put(game, game.Alice, Mastodon);
        var hammer = Put(game, game.Alice, "Loxodon Warhammer");
        await Equip(game, game.Alice, hammer, mastodon);

        game.Script(game.Alice).QueueFromPile(mastodon);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();
        Stats(clone, 3, 5);
        Has(clone);
        Stats(mastodon, 6, 5);

        game.Script(game.Alice).QueueFromPile(hammer);
        var steel = (Permanent)await game.EnterAsync(game.Alice, "Sculpting Steel");
        await game.ResolveAsync();

        steel.AttachedTo.Should().BeNull("attachment is not copied (CR 707.2)");
        Stats(mastodon, 6, 5);
        Has(mastodon, "lifelink", "trample");
        await Equip(game, game.Alice, steel, clone);
        Stats(clone, 6, 5);
        Has(clone, "lifelink", "trample");
    }

    // ── Three seats (CR 800.4a) ──────────────────────────────────────────

    [Fact]
    public async Task ThePlayerWhoStoleTheHostConcedes_ItReturnsStillEquippedWithTheBonus()
    {
        using var game = ThreeSeats();
        var mastodon = Put(game, game.Carol, Mastodon);
        var collar = Put(game, game.Carol, "Basilisk Collar");
        game.SetTurn(game.Carol);
        await Equip(game, game.Carol, collar, mastodon);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueTargets([mastodon]);
        await Cast(game, game.Bob, "Zealous Conscripts", "4R");
        mastodon.Controller.Should().Be(game.Bob);
        Has(mastodon, "deathtouch", "haste", "lifelink");   // haste: the thief's own effect

        var gone = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await gone;

        mastodon.Controller.Should().Be(game.Carol, "the effect that gave the leaver control ends (CR 800.4a)");
        collar.AttachedTo.Should().BeSameAs(mastodon);
        Has(mastodon, "deathtouch", "haste", "lifelink");
    }
}
