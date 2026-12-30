using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.DeckCardBehaviour.BuildContextAurasInAGameTests;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5762 (step 4 of #4206) — Sheltered by Ghosts ("+1/+0 and has lifelink and ward {2}") and Sticky Fingers
/// ("has menace"): their static lines are registered through the card build context, so they are made as the Aura
/// enters and gone as it leaves (CR 611.3a, 400.7). Sheltered is cast; Sticky Fingers is put onto the battlefield,
/// because its quoted trigger is not proved yet and the card is still refused (#4034, #4895).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class BuildContextWardAndMenaceAurasInAGameTests
{
    private const string Sheltered = "Sheltered by Ghosts";
    private const string Sticky = "Sticky Fingers";

    private static async Task<Permanent> Cast(TestGame game, Permanent host, Permanent? exile = null)
    {
        var aura = (Permanent)game.Place(game.Alice, Sheltered, ZoneType.Hand);
        aura.GetEffectiveColors().Should().Equal(ManaColor.White);
        aura.HasType(CardType.Enchantment).Should().BeTrue();
        aura.GetEffectiveSubtypes().Should().Contain(CardSubtype.Aura);
        game.AddMana(game.Alice, "WW");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue($"{Sheltered} is cast");
        if (exile is not null) game.Script(game.Alice).QueueTargets([exile]);
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    /// <summary>The Aura put onto the battlefield attached, not cast (CR 303.4f).</summary>
    private static Permanent Attach(TestGame game, Permanent aura, Permanent host)
    {
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(aura, aura.Zone, ZoneType.Battlefield, game.Alice,
                auraEntry: AuraEntry.AttachedTo(host));
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    private static Permanent Attach(TestGame game, string name, Permanent host) =>
        Attach(game, (Permanent)game.Place(game.Alice, name, ZoneType.Hand), host);

    private static async Task<Permanent> Enchant(TestGame game, string name, Permanent host)
    {
        if (name == Sheltered) return await Cast(game, host);
        var aura = Attach(game, name, host);
        await game.ResolveAsync();
        return aura;
    }

    /// <summary>Sheltered enchants only its caster's creature; Sticky Fingers any creature.</summary>
    private static Player HostSeat(TestGame game, string aura) => aura == Sheltered ? game.Alice : game.Bob;

    private static Player SecondSeat(TestGame game, string aura) => aura == Sheltered ? game.Alice : game.Carol!;

    private static IEnumerable<KeywordAbility> Wards(Permanent permanent) =>
        permanent.Abilities.OfType<KeywordAbility>().Where(k => k.Keyword == "Ward");

    private static IEnumerable<TriggeredAbility> WardTriggers(Permanent permanent) =>
        permanent.Abilities.OfType<TriggeredAbility>().Where(t => t.KeywordName == "Ward");

    private static void AssertEnchanted(string aura, Permanent host)
    {
        var expected = aura == Sheltered ? (3, 2) : (2, 2);
        (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be(expected, $"{aura} is on {host.Name}");
        CombatAbilities.HasKeyword(host, "Lifelink").Should().Be(aura == Sheltered);
        CombatAbilities.HasKeyword(host, "Menace").Should().Be(aura == Sticky);
        Wards(host).Select(k => k.Arg).Should().Equal(aura == Sheltered ? [2] : []);
        WardTriggers(host).Should().HaveCount(aura == Sheltered ? 1 : 0, "ward is a triggered ability (CR 702.21a)");
    }

    private static void AssertPrinted(Permanent host)
    {
        (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be((2, 2), $"{host.Name} is as printed");
        CombatAbilities.HasKeyword(host, "Lifelink").Should().BeFalse();
        CombatAbilities.HasKeyword(host, "Menace").Should().BeFalse();
        Wards(host).Should().BeEmpty();
        WardTriggers(host).Should().BeEmpty();
    }

    // ---- X1, D1, D2: Sheltered by Ghosts, cast at three seats ----

    [Fact]
    [Validates(Sheltered, 1)]
    [Validates(Sheltered, 2)]
    [Validates(Sheltered, 3)]
    public async Task ShelteredByGhosts_EnchantsOnlyItsCastersCreature_ExilesAnOpponentsPermanent_AndBoostsIt()
    {
        using var game = ThreeSeats();
        var bobs = On(game, game.Bob, "Grizzly Bears");
        var stone = On(game, game.Carol!, "Mind Stone");
        var forest = On(game, game.Carol!, "Forest");
        var aura = (Permanent)game.Place(game.Alice, Sheltered, ZoneType.Hand);
        game.AddMana(game.Alice, "WW");

        (await game.CastAsync(game.Alice, aura)).Should().BeFalse("enchant creature you control");
        aura.Zone.Should().Be(ZoneType.Hand);
        var mine = On(game, game.Alice, "Grizzly Bears");
        (await game.CastAsync(game.Alice, aura, mine)).Should().BeTrue();
        game.Script(game.Alice).QueueTargets([stone]);
        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(mine);
        AssertEnchanted(Sheltered, mine);
        AssertPrinted(bobs);
        game.Script(game.Alice).TargetRequestsSeen
            .Where(r => r.LegalCandidates.Contains(stone)).Should().NotBeEmpty()
            .And.OnlyContain(r => r.LegalCandidates.Contains(bobs)
                && !r.LegalCandidates.Contains(mine) && !r.LegalCandidates.Contains(forest), "nonland, an opponent controls");
        stone.Zone.Should().Be(ZoneType.Exile);
        bobs.Zone.Should().Be(ZoneType.Battlefield);

        game.Leave(aura, ZoneType.Hand);

        stone.Zone.Should().Be(ZoneType.Battlefield, "until this Aura leaves (CR 610.3)");
        stone.Controller.Should().BeSameAs(game.Carol);
        AssertPrinted(mine);
    }

    // D2 — CR 610.3a: a regression guard.
    [Fact]
    public async Task ShelteredByGhosts_LeavesBeforeItsTriggerResolves_NothingIsExiled()
    {
        using var game = ThreeSeats();
        var mine = On(game, game.Alice, "Grizzly Bears");
        var stone = On(game, game.Bob, "Mind Stone");
        var aura = (Permanent)game.Enter(game.Alice, Sheltered);
        aura.AttachedTo.Should().BeSameAs(mine);
        game.Script(game.Alice).QueueTargets([stone]);

        game.Leave(aura, ZoneType.Graveyard);
        await game.ResolveAsync();

        stone.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [Validates(Sheltered, 3)]
    public async Task ShelteredByGhosts_GivesLifelinkInCombat()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Sheltered], Battlefield: ["Grizzly Bears", "Plains", "Plains"]), new(), new());
        var aura = table.In(table.Alice, ZoneType.Hand, Sheltered);
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(bears.InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)));

        table.Problems.Should().BeEmpty();
        table.Bob.LifeTotal.Should().Be(17, "3 power");
        table.Alice.LifeTotal.Should().Be(23, "lifelink (CR 702.15b)");
    }

    // D1 — CR 702.21a.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Sheltered, 3)]
    public async Task ShelteredByGhosts_Ward_CountersAnOpponentsSpellUnlessItsControllerPaysTwo(bool pays)
    {
        using var game = ThreeSeats();
        var mine = On(game, game.Alice, "Grizzly Bears");
        await Cast(game, mine);
        var bolt = game.Place(game.Carol!, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Carol!, pays ? "RRR" : "R");
        if (pays) game.Script(game.Carol!).QueueYesNo(true);

        (await game.CastAsync(game.Carol!, bolt, mine)).Should().BeTrue();
        await game.ResolveAsync();

        mine.Zone.Should().Be(pays ? ZoneType.Graveyard : ZoneType.Battlefield);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ShelteredByGhosts_Ward_DoesNotTaxItsControllersOwnSpell()
    {
        using var game = ThreeSeats();
        var mine = On(game, game.Alice, "Grizzly Bears");
        await Cast(game, mine);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");

        (await game.CastAsync(game.Alice, bolt, mine)).Should().BeTrue();
        await game.ResolveAsync();

        mine.Zone.Should().Be(ZoneType.Graveyard);
    }

    // D3 — CR 109.5, 702.21a: with the creature and the Aura both Carol's, Alice is the opponent who pays.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShelteredByGhosts_AfterAControlChange_WardFollowsTheNewController(bool carolCasts)
    {
        using var game = ThreeSeats();
        var host = On(game, game.Alice, "Grizzly Bears");
        var aura = await Cast(game, host);
        var registered = game.Services.Effects.EffectCount;

        host.ChangeController(game.Carol!);
        aura.ChangeController(game.Carol!);
        game.CheckStateBasedActions();
        aura.AttachedTo.Should().BeSameAs(host);
        AssertEnchanted(Sheltered, host);
        game.Services.Effects.EffectCount.Should().Be(registered);

        var caster = carolCasts ? game.Carol! : game.Alice;
        var bolt = game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(caster, "R");
        (await game.CastAsync(caster, bolt, host)).Should().BeTrue();
        await game.ResolveAsync();

        host.Zone.Should().Be(carolCasts ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // ---- Sticky Fingers, put onto the battlefield ----

    [Fact]
    [Validates(Sticky, 1)]
    public async Task StickyFingers_PutOntoTheBattlefield_EnchantsOnlyACreature_OfAnyPlayer()
    {
        using var game = ThreeSeats();
        var stone = On(game, game.Alice, "Mind Stone");
        On(game, game.Bob, "Mountain");
        var bears = On(game, game.Carol!, "Grizzly Bears");

        var aura = (Permanent)game.Enter(game.Alice, Sticky);
        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(bears);
        AssertEnchanted(Sticky, bears);
        aura.AttachTo(stone);
        game.CheckStateBasedActions();
        aura.Zone.Should().Be(ZoneType.Graveyard, "enchant creature (CR 704.5m)");
        AssertPrinted(bears);
    }

    // D4 — CR 702.111b.
    [Fact]
    public async Task StickyFingers_TheEnchantedCreatureHasMenace_OneCreatureCannotBlockIt()
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: ["Grizzly Bears", Sticky]), new(Battlefield: ["Hill Giant"]), new());
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var giant = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant").InstanceId;
        ((Permanent)table.In(table.Alice, ZoneType.Battlefield, Sticky)).AttachTo(bears);
        table.Attack.Add(bears.InstanceId);
        PromptDto? asked = null;
        string? refusal = null;
        table.Observe = prompt =>
        {
            if (asked is not null || !prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))) return;
            asked = prompt;
            // Without menace the block would be accepted here, and the table's own answer would find no prompt.
            if (prompt.AttackerBlockRules?.Any(r => r.MinBlockers == 2) != true) return;
            try
            {
                table.Facade.SubmitAsync(new DeclareBlockersCommand(
                    [new BlockerDeclarationDto(giant, bears.InstanceId)]) { PlayerId = prompt.PlayerId }).GetAwaiter().GetResult();
            }
            catch (Exception ex) { refusal = ex.GetBaseException().Message; }
        };

        await table.RunAsync(_ => null, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        asked!.AttackerBlockRules.Should().ContainSingle(r => r.MinBlockers == 2);
        refusal.Should().Contain("Illegal block").And.Contain("2 or more creatures");
        table.Bob.LifeTotal.Should().Be(18, "the Bears are unblocked");
    }

    // D5 — CR 603.10a, 109.5: the Aura's controller draws, though the creature is an opponent's. A regression guard
    // (it passes without the change); line 3 is proved here.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Sticky, 3)]
    public async Task StickyFingers_TheEnchantedCreatureDies_TheAurasControllerDrawsOne(bool auraStolen)
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Bob, "Grizzly Bears");
        var aura = Attach(game, Sticky, bears);
        if (auraStolen)
        {
            aura.ChangeController(game.Carol!);
            game.CheckStateBasedActions();
        }
        var drawn = game.Record<CardDrawnEvent>();
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");

        (await game.CastAsync(game.Alice, bolt, bears)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        aura.Zone.Should().Be(ZoneType.Graveyard);
        drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(auraStolen ? game.Carol : game.Alice);
    }

    // D6 — the quoted trigger is #4034's: a regression guard.
    [Fact]
    public async Task ShelteredByGhostsIsOffered_AndStickyFingersIsNot_InAThreeSeatGame()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Sheltered, Sticky], Battlefield: ["Plateau", "Plateau", "Grizzly Bears"]),
            new(Battlefield: ["Ornithopter"]), new());
        var sheltered = table.In(table.Alice, ZoneType.Hand, Sheltered).InstanceId;
        var sticky = table.In(table.Alice, ZoneType.Hand, Sticky).InstanceId;
        List<Guid>? offered = null;

        await table.RunAsync(p =>
        {
            if (table.AliceTurn && table.IsMain && p.LegalActions is { } actions)
                offered ??= [.. actions.CastableCardIds];
            return null;
        }, _ => null);

        table.Problems.Should().BeEmpty();
        offered.Should().NotBeNull().And.Contain(sheltered).And.NotContain(sticky);
    }

    // ---- X2: the Aura leaves and enters again (CR 400.7) ----

    [Theory]
    [InlineData(Sheltered)]
    [InlineData(Sticky)]
    public async Task TheAuraBounced_ItsEffectEnds_AndBackAgainItAffectsOnlyTheSecondCreature(string name)
    {
        using var game = ThreeSeats();
        var first = On(game, HostSeat(game, name), "Grizzly Bears");
        var second = On(game, SecondSeat(game, name), "Grizzly Bears");
        var effects = game.Services.Effects.EffectCount;
        var aura = await Enchant(game, name, first);
        AssertEnchanted(name, first);

        game.Leave(aura, ZoneType.Hand);
        AssertPrinted(first);
        game.Services.Effects.EffectCount.Should().Be(effects);

        if (name == Sheltered)
        {
            game.AddMana(game.Alice, "WW");
            (await game.CastAsync(game.Alice, aura, second)).Should().BeTrue();
            await game.ResolveAsync();
        }
        else Attach(game, aura, second);

        aura.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(name, second);
        AssertPrinted(first);
    }

    // ---- X3: the enchanted creature leaves and returns (CR 400.7); the Sticky Fingers case is a regression guard ----

    [Theory]
    [InlineData(Sheltered)]
    [InlineData(Sticky)]
    public async Task TheEnchantedCreatureLeavesAndReturns_TheAuraDiesAndTheNewObjectIsNotAffected(string name)
    {
        using var game = ThreeSeats();
        var host = On(game, HostSeat(game, name), "Grizzly Bears");
        var stone = On(game, game.Bob, "Mind Stone");
        var effects = game.Services.Effects.EffectCount;
        var aura = name == Sheltered ? await Cast(game, host, stone) : await Enchant(game, name, host);

        game.Leave(host, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield, HostSeat(game, name));
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        AssertPrinted(host);
        game.Services.Effects.EffectCount.Should().Be(effects);
        stone.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ---- X4: no longer a legal object (CR 704.5m) ----

    [Theory]
    [InlineData(Sheltered)]
    [InlineData(Sticky)]
    public async Task OnAnAnimatedLandThatStopsBeingACreature_FallsOff(string name)
    {
        using var game = ThreeSeats();
        var seat = HostSeat(game, name);
        var vault = On(game, seat, "Mutavault");
        var animate = vault.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
        game.AddMana(seat, "1");
        (await game.ActivateAsync(seat, animate)).Should().BeTrue();
        await game.ResolveAsync();
        var effects = game.Services.Effects.EffectCount;
        var aura = await Enchant(game, name, vault);
        CombatAbilities.HasKeyword(vault, name == Sheltered ? "Lifelink" : "Menace").Should().BeTrue();

        await game.RunTurnAsync(game.Alice, turn: 1); // the animation ends at cleanup (CR 514.2)
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        vault.IsEffectivelyCreature().Should().BeFalse();
        Wards(vault).Should().BeEmpty();
        CombatAbilities.HasKeyword(vault, "Menace").Should().BeFalse();
        CombatAbilities.HasKeyword(vault, "Lifelink").Should().BeFalse();
        game.Services.Effects.EffectCount.Should().BeLessThanOrEqualTo(effects);
    }

    // ---- X5, X6: control changes (CR 109.5) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShelteredByGhosts_WhenAnotherPlayerGainsControlOfTheCreatureOrTheAura_FallsOff(bool stealAura)
    {
        using var game = ThreeSeats();
        var host = On(game, game.Alice, "Grizzly Bears");
        var stone = On(game, game.Bob, "Mind Stone");
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, host, stone);
        stone.Zone.Should().Be(ZoneType.Exile);

        (stealAura ? aura : host).ChangeController(game.Carol!);
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard, "enchant creature you control (CR 704.5m)");
        AssertPrinted(host);
        game.Services.Effects.EffectCount.Should().Be(effects);
        stone.Zone.Should().Be(ZoneType.Battlefield, "the Aura left the battlefield");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StickyFingers_AControlChange_OfTheCreatureOrTheAura_LeavesTheMenace(bool stealAura)
    {
        using var game = ThreeSeats();
        var host = On(game, game.Bob, "Grizzly Bears");
        var aura = Attach(game, Sticky, host);
        var registered = game.Services.Effects.EffectCount;

        (stealAura ? aura : host).ChangeController(game.Carol!);
        game.CheckStateBasedActions();

        aura.AttachedTo.Should().BeSameAs(host);
        AssertEnchanted(Sticky, host);
        game.Services.Effects.EffectCount.Should().Be(registered);
    }

    // ---- X7, X8: copies (CR 707) ----

    [Theory]
    [InlineData(Sheltered)]
    [InlineData(Sticky)]
    public async Task ATokenCopyOfTheEnchantedCreature_HasNoneOfTheAurasAbilities(string name)
    {
        using var game = ThreeSeats();
        var host = On(game, HostSeat(game, name), "Grizzly Bears");
        await Enchant(game, name, host);

        var token = await CopyToken(game, host);

        AssertPrinted(token);
        AssertEnchanted(name, host);
    }

    [Theory]
    [InlineData(Sheltered)]
    [InlineData(Sticky)]
    public async Task ATokenCopyOfTheAura_HasItsOwnEffect_AndKeepsItWhenTheOriginalLeaves(string name)
    {
        using var game = ThreeSeats();
        var first = On(game, HostSeat(game, name), "Grizzly Bears");
        var stones = new[] { On(game, game.Bob, "Mind Stone"), On(game, game.Carol!, "Mind Stone") };
        var original = name == Sheltered ? await Cast(game, first, stones[0]) : await Enchant(game, name, first);
        var second = On(game, SecondSeat(game, name), "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(second);
        if (name == Sheltered) game.Script(game.Alice).QueueTargets([stones[1]]);

        var copy = await CopyToken(game, original);
        await game.ResolveAsync();

        copy.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(name, first);
        AssertEnchanted(name, second);
        if (name == Sheltered) stones.Should().OnlyContain(s => s.Zone == ZoneType.Exile, "each Aura exiled one");

        game.Leave(original, ZoneType.Exile);
        await game.ResolveAsync();

        AssertPrinted(first);
        AssertEnchanted(name, second);
        if (name == Sheltered) stones.Select(s => s.Zone).Should().Equal(ZoneType.Battlefield, ZoneType.Exile);
    }

    // CR 707.2 — a permanent that enters as a copy of the Aura has its own static effect.
    [Theory]
    [InlineData(Sheltered)]
    [InlineData(Sticky)]
    public async Task CopyEnchantmentAsACopyOfTheAura_HasItsOwnEffect_AndLosesItWhenItLeaves(string name)
    {
        using var game = ThreeSeats();
        var first = On(game, HostSeat(game, name), "Grizzly Bears");
        var original = await Enchant(game, name, first);
        var second = On(game, SecondSeat(game, name), "Grizzly Bears");
        var effects = game.Services.Effects.EffectCount;
        var copier = (Permanent)game.Place(game.Alice, "Copy Enchantment", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(original);
        game.Script(game.Alice).QueueFromPile(second);
        game.AddMana(game.Alice, "2U");

        (await game.CastAsync(game.Alice, copier)).Should().BeTrue();
        await game.ResolveAsync();

        copier.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(name, first);
        AssertEnchanted(name, second);
        game.Leave(copier, ZoneType.Exile);
        await game.ResolveAsync();
        game.Services.Effects.EffectCount.Should().Be(effects);
        AssertEnchanted(name, first);
        AssertPrinted(second);
    }

    // ---- X9: a fork of the game ----

    [Theory]
    [InlineData(Sheltered)]
    [InlineData(Sticky)]
    public async Task InAFork_TheEffectFollowsTheForksAura(string name)
    {
        using var game = ThreeSeats();
        var host = On(game, HostSeat(game, name), "Grizzly Bears");
        var aura = await Enchant(game, name, host);

        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkAura = (Permanent)fork.CardMap[aura.InstanceId];
        var forkHost = (Permanent)fork.CardMap[host.InstanceId];
        using (forkGame.EnterScope())
        {
            AssertEnchanted(name, forkHost);
            forkGame.Services.Zones.MoveCard(forkAura, ZoneType.Battlefield, ZoneType.Graveyard);
            AssertPrinted(forkHost);
        }
        AssertEnchanted(name, host);
        aura.AttachedTo.Should().BeSameAs(host);
    }

    // ---- X10: a player leaves (CR 800.4a) ----

    [Fact]
    public async Task ShelteredsControllerConcedesAtThreeSeats_ItsEffectIsGoneAndTheExiledPermanentReturns()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Sheltered], Battlefield: ["Plains", "Plains", "Grizzly Bears"]),
            new(), new(Battlefield: ["Mind Stone"]));
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Sheltered);
        var stone = table.In(table.Carol, ZoneType.Battlefield, "Mind Stone");
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        table.PreferTargets.Add(stone.InstanceId);
        var before = table.Facade.ContinuousEffects.EffectCount;
        var cast = false;
        int? effectsAttached = null;
        ZoneType? stoneAttached = null;

        await table.RunAsync(prompt =>
        {
            if (effectsAttached is not null || !table.IsMain || table.StackCount != 0) return null;
            if (!cast && table.AliceTurn) { cast = true; return LiveTable.Cast(aura); }
            if (aura.Zone == ZoneType.Battlefield)
            {
                stoneAttached = stone.Zone;
                effectsAttached = table.Facade.ContinuousEffects.EffectCount;
                _ = table.Facade.ConcedeAsync(table.Alice.Id);
            }
            return null;
        }, _ => null, maxTurns: 2);

        // The departure retires the open priority prompt, so the harness's pass to it is refused (CR 800.4).
        table.Problems.Where(p => !p.Contains("no pending prompt", StringComparison.Ordinal)).Should().BeEmpty();
        stoneAttached.Should().Be(ZoneType.Exile);
        effectsAttached.Should().Be(before + 1);
        table.Facade.ContinuousEffects.EffectCount.Should().Be(before);
        stone.Zone.Should().Be(ZoneType.Battlefield, "the Aura left the game (CR 610.3, 800.4a)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StickyFingers_APlayerConcedesAtThreeSeats_TheAuraAndItsEffectAreGone(bool hostOwnerLeaves)
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: [Sticky]), new(Battlefield: ["Grizzly Bears"]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Sticky);
        var host = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var before = table.Facade.ContinuousEffects.EffectCount;
        aura.AttachTo(host);
        var conceded = false;

        await table.RunAsync(prompt =>
        {
            if (conceded || !table.IsMain) return null;
            conceded = true;
            _ = table.Facade.ConcedeAsync(hostOwnerLeaves ? table.Bob.Id : table.Alice.Id);
            return null;
        }, _ => null, maxTurns: 2);

        table.Problems.Where(p => !p.Contains("no pending prompt", StringComparison.Ordinal)).Should().BeEmpty();
        conceded.Should().BeTrue();
        before.Should().BePositive();
        table.Facade.ContinuousEffects.EffectCount.Should().Be(before - 1);
        if (hostOwnerLeaves)
        {
            table.Alice.Zones.Graveyard.GetCards().Should().Contain(aura, "CR 704.5m");
        }
        else
        {
            table.Alice.Zones.Battlefield.GetCards().Should().NotContain(aura);
            using var scope = table.Facade.Game.EnterScope();
            AssertPrinted(host);
        }
    }

    // ---- X11: one board wipe ----

    [Fact]
    public async Task ABoardWipeOfTheHosts_PutsEveryAuraInTheGraveyardAndLeavesNoEffect()
    {
        using var game = ThreeSeats();
        var mine = On(game, game.Alice, "Grizzly Bears");
        var bears = On(game, game.Bob, "Grizzly Bears");
        var stone = On(game, game.Carol!, "Mind Stone");
        var effects = game.Services.Effects.EffectCount;
        var triggers = game.Services.Triggers.RegisteredCount;
        var sheltered = await Cast(game, mine, stone);
        var sticky = await Enchant(game, Sticky, bears);
        var moves = game.Record<CardMovedEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            foreach (var host in new[] { mine, bears })
                game.Services.Zones.MoveCard(host, ZoneType.Battlefield, ZoneType.Graveyard);
        }
        await game.ResolveAsync();

        foreach (var aura in new[] { sheltered, sticky })
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
            moves.Should().ContainSingle(m => m.Card == aura);
        }
        stone.Zone.Should().Be(ZoneType.Battlefield);
        drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Services.Effects.EffectCount.Should().Be(effects);
        game.Services.Triggers.RegisteredCount.Should().Be(triggers);
    }

    // ---- save and replay ----

    [Fact]
    public async Task ARestoredSavedGame_HasTheAurasEffects()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: [Sheltered], Battlefield: ["Grizzly Bears", "Plains", "Plains"]),
            new(Battlefield: ["Mind Stone"]), new());
        var table = Position();
        using var original = table.Facade;
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Sheltered);
        var stone = table.In(table.Bob, ZoneType.Battlefield, "Mind Stone");
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        table.PreferTargets.Add(stone.InstanceId);
        GameSnapshot? saved = null;
        table.Observe = _ =>
        {
            if (saved is null && stone.Zone == ZoneType.Exile && table.StackCount == 0) saved = original.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)));

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        using var scope = restored.Game.EnterScope();
        var bears = (Permanent)restored.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Grizzly Bears");
        AssertEnchanted(Sheltered, bears);
        restored.Bob.Zones.Exile.GetCards().Should().ContainSingle(c => c.Name == "Mind Stone");
    }

    // ---- performance bound: registrations grow linearly ----

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void RegistrationsScaleWithTheNumberOfAuras(int copies)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Grizzly Bears");
        var auras = Enumerable.Range(0, copies).SelectMany(_ => new[] { Sheltered, Sticky })
            .Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        var services = game.Services;
        var effects = services.Effects.EffectCount;
        var handlers = ((EventBus)services.EventBus).HandlerCount;

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        services.Effects.EffectCount.Should().Be(effects + 2 * copies, "Sheltered and Sticky Fingers register one each");

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Exile);
        services.Effects.EffectCount.Should().Be(effects);
        ((EventBus)services.EventBus).HandlerCount.Should().Be(handlers);
    }
}
