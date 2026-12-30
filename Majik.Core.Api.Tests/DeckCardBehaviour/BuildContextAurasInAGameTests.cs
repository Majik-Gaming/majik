using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5758 (step 1 of #4206) — Auras whose static lines are registered through
/// the card build context: made as the Aura enters, gone as it leaves (CR 611.3a,
/// 400.7), for the permanent it is attached to now (CR 303.4). Every Aura is
/// cast or entered in a real game.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("registered effects follow changes in attachment and survive game forks with the right source and target")]
public sealed class BuildContextAurasInAGameTests
{
    private const string Seas = "Spreading Seas";
    private const string Claim = "Sea's Claim";
    private const string Blight = "Crippling Blight";

    private static readonly string[] Library = ["Memnite", "Forest", "Island", "Swamp"];

    internal static TestGame ThreeSeats() =>
        new(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));

    internal static Permanent On(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static Permanent Host(TestGame game, Player player, string aura) =>
        On(game, player, aura == Blight ? "Grizzly Bears" : "Mountain");

    private static async Task<Permanent> Cast(TestGame game, string name, Permanent host)
    {
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "UUBB");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    private static void AssertEnchanted(TestGame game, string aura, Permanent host)
    {
        if (aura == Blight)
        {
            host.GetEffectivePower().Should().Be(1);
            host.GetEffectiveToughness().Should().Be(1);
            game.Services.Effects.HasRestriction(host, CombatRestriction.CannotBlock).Should().BeTrue();
            game.Services.Effects.HasRestriction(host, CombatRestriction.CannotAttack).Should().BeFalse();
        }
        else
        {
            CurrentCharacteristics.HasSubtype(host, CardSubtype.Island).Should().BeTrue($"{host.Name} is an Island");
            CurrentCharacteristics.HasSubtype(host, CardSubtype.Mountain).Should().BeFalse();
            Mana(game, host).Should().Be("U");
        }
    }

    private static void AssertPrinted(TestGame game, string aura, Permanent host)
    {
        if (aura == Blight)
        {
            host.GetEffectivePower().Should().Be(2);
            host.GetEffectiveToughness().Should().Be(2);
            game.Services.Effects.HasRestriction(host, CombatRestriction.CannotBlock).Should().BeFalse();
        }
        else
        {
            CurrentCharacteristics.HasSubtype(host, CardSubtype.Island).Should().BeFalse($"{host.Name} is no Island");
            CurrentCharacteristics.HasSubtype(host, CardSubtype.Mountain).Should().BeTrue();
            Mana(game, host).Should().Be("R");
        }
    }

    private static string Mana(TestGame game, Permanent land) => string.Join(",",
        EffectiveManaAbilities.For(land, game.Services.Effects)
            .Select(a => a.ManaGenerated.ToString().Trim('{', '}')).Distinct().Order());

    // ---- X1: cast, at three seats ----

    [Fact]
    [Validates(Seas, 1)]
    [Validates(Seas, 2)]
    [Validates(Seas, 3)]
    public async Task SpreadingSeas_CastOnAnOpponentsLandAtThreeSeats_MakesItAnIslandAndItsCasterDrawsOne()
    {
        using var game = ThreeSeats();
        var mountain = On(game, game.Carol, "Mountain");
        var other = On(game, game.Bob, "Mountain");
        var drawn = game.Record<CardDrawnEvent>();
        var top = game.Alice.Zones.Library.GetCards().First();

        await Cast(game, Seas, mountain);

        AssertEnchanted(game, Seas, mountain);
        AssertPrinted(game, Seas, other);
        drawn.Should().ContainSingle().Which.Should().Match<CardDrawnEvent>(
            d => ReferenceEquals(d.Card, top) && d.Player == game.Alice);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        game.Carol.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    [Validates(Claim, 1)]
    [Validates(Claim, 2)]
    public async Task SeasClaim_CastOnAnOpponentsLandAtThreeSeats_MakesOnlyThatLandAnIsland()
    {
        using var game = ThreeSeats();
        var mountain = On(game, game.Carol, "Mountain");
        var other = On(game, game.Bob, "Mountain");
        var drawn = game.Record<CardDrawnEvent>();

        await Cast(game, Claim, mountain);

        AssertEnchanted(game, Claim, mountain);
        AssertPrinted(game, Claim, other);
        drawn.Should().BeEmpty();
    }

    [Fact]
    [Validates(Blight, 1)]
    [Validates(Blight, 2)]
    public async Task CripplingBlight_CastOnAnOpponentsCreature_ShrinksItAndItIsNotAskedToBlock()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Blight], Battlefield: ["Hill Giant", "Swamp"]),
            new(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Blight);
        var giant = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var free = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Runeclaw Bear");
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(giant.InstanceId);
        (int Power, int Toughness)? enchanted = null;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura), () =>
        {
            aura.AttachedTo.Should().BeSameAs(bears);
            enchanted = (bears.GetEffectivePower(), bears.GetEffectiveToughness());
            free.GetEffectivePower().Should().Be(2);
            return null;
        }));

        table.Problems.Should().BeEmpty();
        enchanted.Should().Be((1, 1));
        var blocks = table.Prompts.Single(p => p.PlayerId == table.Bob.Id && p.EligibleBlockerIds is not null);
        blocks.EligibleBlockerIds.Should().NotContain(bears.InstanceId);
        blocks.EligibleBlockerIds.Should().Contain(free.InstanceId);
    }

    [Fact]
    public async Task AllThreeAreOfferedInAThreeSeatGame()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Seas, Claim, Blight], Battlefield: ["Underground Sea", "Underground Sea"]),
            new(Battlefield: ["Grizzly Bears", "Mountain"]), new());
        var hand = table.Alice.Zones.Hand.GetCards().ToList();
        List<Guid>? offered = null;

        await table.RunAsync(p =>
        {
            if (table.AliceTurn && table.IsMain && p.LegalActions is { } actions)
                offered ??= [.. actions.CastableCardIds];
            return null;
        }, _ => null);

        table.Problems.Should().BeEmpty();
        offered.Should().NotBeNull().And.Contain(hand.Select(c => c.InstanceId));
    }

    // ---- A5, A6 ----

    [Fact]
    public async Task CripplingBlight_OnAOneToughnessCreature_ItDiesAndTheAuraFollows()
    {
        using var game = ThreeSeats();
        var memnite = On(game, game.Bob, "Memnite");

        var aura = (Permanent)game.Place(game.Alice, Blight, ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, aura, memnite)).Should().BeTrue();
        await game.ResolveAsync();

        memnite.Zone.Should().Be(ZoneType.Graveyard);
        aura.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    [InlineData(Blight)]
    public async Task ATargetThatLeavesBeforeResolution_TheSpellDoesNotResolveAndNothingIsRegistered(string name)
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, name);
        var other = Host(game, game.Carol, name);
        var drawn = game.Record<CardDrawnEvent>();
        var effects = game.Services.Effects.EffectCount;
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "UUBB");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue();

        game.Leave(host, ZoneType.Hand);
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        AssertPrinted(game, name, other);
        game.Services.Effects.EffectCount.Should().Be(effects);
        drawn.Should().BeEmpty();
    }

    // CR 702.5a, 601.2c — only what the enchant ability names is a target.
    [Theory]
    [InlineData(Seas, "Grizzly Bears")]
    [InlineData(Claim, "Grizzly Bears")]
    [InlineData(Blight, "Mountain")]
    public async Task WithNoPermanentTheAuraCanEnchant_ItCannotBeCast(string name, string onlyPermanent)
    {
        using var game = ThreeSeats();
        On(game, game.Bob, onlyPermanent);
        var aura = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "UUBB");

        (await game.CastAsync(game.Alice, aura)).Should().BeFalse();
        aura.Zone.Should().Be(ZoneType.Hand);

        // With one it can enchant, the same card is cast.
        var legal = Host(game, game.Carol, name);
        (await game.CastAsync(game.Alice, aura, legal)).Should().BeTrue();
        await game.ResolveAsync();
        ((Permanent)aura).AttachedTo.Should().BeSameAs(legal);
    }

    // ---- X2, X3: leaving and returning (CR 400.7) ----

    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    [InlineData(Blight)]
    public async Task TheAuraBounced_ItsEffectEnds_AndCastAgainItAffectsOnlyTheSecondPermanent(string name)
    {
        using var game = ThreeSeats();
        var first = Host(game, game.Bob, name);
        var second = Host(game, game.Carol, name);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, name, first);

        game.Leave(aura, ZoneType.Hand);
        AssertPrinted(game, name, first);
        game.Services.Effects.EffectCount.Should().Be(effects);

        game.AddMana(game.Alice, "UUBB");
        (await game.CastAsync(game.Alice, aura, second)).Should().BeTrue();
        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(game, name, second);
        AssertPrinted(game, name, first);
    }

    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    [InlineData(Blight)]
    public async Task TheEnchantedPermanentLeavesAndReturns_TheAuraDiesAndTheNewObjectIsNotAffected(string name)
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, name);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, name, host);
        AssertEnchanted(game, name, host);

        game.Leave(host, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        AssertPrinted(game, name, host);
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    // ---- X4: no longer a legal object (CR 704.5m) ----

    [Fact]
    public async Task CripplingBlight_OnAnAnimatedLandThatStopsBeingACreature_FallsOff()
    {
        using var game = ThreeSeats();
        var vault = On(game, game.Bob, "Mutavault");
        On(game, game.Bob, "Wastes");
        var animate = vault.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
        game.AddMana(game.Bob, "1");
        (await game.ActivateAsync(game.Bob, animate)).Should().BeTrue();
        await game.ResolveAsync();
        var effects = game.Services.Effects;
        var aura = await Cast(game, Blight, vault);
        vault.GetEffectivePower().Should().Be(1);
        effects.HasRestriction(vault, CombatRestriction.CannotBlock).Should().BeTrue();

        await game.RunTurnAsync(game.Alice, turn: 1); // the animation ends at cleanup (CR 514.2)
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        effects.HasRestriction(vault, CombatRestriction.CannotBlock).Should().BeFalse();
    }

    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    public async Task ALandAuraOnAPermanentThatStopsBeingALand_FallsOff(string name)
    {
        using var game = ThreeSeats();
        var host = On(game, game.Bob, "Mountain");
        var bears = On(game, game.Carol, "Grizzly Bears");
        var aura = await Cast(game, name, host);

        // Arranged: an effect of another permanent that takes the land type away.
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Land)),
                new LayerPart.Type(TypeChange.Remove(types: [CardType.Land]))),
            Layer.Type, bears));
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        CurrentCharacteristics.HasSubtype(host, CardSubtype.Island).Should().BeFalse();
    }

    // ---- X5, X6: control changes (CR 109.5, 613.7) ----

    [Theory]
    [InlineData(Seas, false)]
    [InlineData(Claim, false)]
    [InlineData(Blight, false)]
    [InlineData(Seas, true)]
    [InlineData(Claim, true)]
    [InlineData(Blight, true)]
    public async Task AControlChange_OfThePermanentOrOfTheAura_LeavesTheStaticEffect(string name, bool stealAura)
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, name);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, name, host);
        var registered = game.Services.Effects.EffectCount;

        (stealAura ? aura : host).ChangeController(game.Carol);
        game.CheckStateBasedActions();

        aura.AttachedTo.Should().BeSameAs(host);
        AssertEnchanted(game, name, host);
        game.Services.Effects.EffectCount.Should().Be(registered);
        game.Leave(aura, ZoneType.Exile);
        AssertPrinted(game, name, host);
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    // ---- A1: CR 305.7 ----

    [Fact]
    public async Task SpreadingSeas_OnMutavault_TakesItsAbilitiesUntilItLeaves()
    {
        using var game = ThreeSeats();
        var vault = On(game, game.Bob, "Mutavault");
        On(game, game.Bob, "Wastes");
        var animate = vault.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
        var printedMana = Mana(game, vault);

        var aura = await Cast(game, Seas, vault);

        CurrentCharacteristics.HasSubtype(vault, CardSubtype.Island).Should().BeTrue();
        vault.Name.Should().Be("Mutavault");
        Mana(game, vault).Should().Be("U");
        game.AddMana(game.Bob, "1");
        (await game.ActivateAsync(game.Bob, animate)).Should().BeFalse("the ability is gone (CR 305.7)");

        game.Leave(aura, ZoneType.Exile);

        CurrentCharacteristics.HasSubtype(vault, CardSubtype.Island).Should().BeFalse();
        Mana(game, vault).Should().Be(printedMana).And.NotBe("U");
        (await game.ActivateAsync(game.Bob, animate)).Should().BeTrue();
    }

    // CR 305.7 takes only what the land's rules text and old land types give: an ability another effect
    // gave it, even one with an earlier timestamp, stays.
    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    public async Task ALandAura_LeavesAnAbilityAnotherEffectGaveTheLand(string name)
    {
        using var game = ThreeSeats();
        var host = On(game, game.Alice, "Mountain");
        game.Services.Effects.Register(AbilityEffects.Grant(host, "Hexproof"));

        var aura = await Cast(game, name, host);

        AssertEnchanted(game, name, host);
        CombatAbilities.HasKeyword(host, "Hexproof").Should().BeTrue();
        game.Leave(aura, ZoneType.Exile);
        CombatAbilities.HasKeyword(host, "Hexproof").Should().BeTrue();
        AssertPrinted(game, name, host);
    }

    // ---- A2: CR 613.7 ----

    [Theory]
    [InlineData(Seas, false)]
    [InlineData(Seas, true)]
    [InlineData(Claim, false)]
    [InlineData(Claim, true)]
    public async Task BloodMoonAndALandAura_ApplyInTimestampOrder_AlsoAfterTheAuraChangesController(string name, bool moonFirst)
    {
        using var game = ThreeSeats();
        var land = On(game, game.Bob, "Steam Vents");
        if (moonFirst) game.Enter(game.Carol, "Blood Moon");
        var aura = await Cast(game, name, land);
        if (!moonFirst) game.Enter(game.Carol, "Blood Moon");
        var expected = moonFirst ? "U" : "R";

        Mana(game, land).Should().Be(expected);
        aura.ChangeController(game.Carol);
        game.CheckStateBasedActions();
        Mana(game, land).Should().Be(expected, "a control change gives no new timestamp (CR 613.7)");
    }

    // ---- A3, A4: the draw trigger ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpreadingSeas_TheDrawOnTheStack_IsItsTriggersControllers(bool auraStolen)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Seas], Battlefield: ["Island", "Island"], Library: ["Memnite"]),
            new(Battlefield: ["Mountain"], Library: ["Forest"]), new(Library: ["Swamp"]));
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Seas);
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, "Mountain").InstanceId);
        var drawn = new List<CardDrawnEvent>();
        table.Facade.EventBus.Subscribe<CardDrawnEvent>(drawn.Add);
        var cast = false;
        var acted = false;

        await table.RunAsync(_ =>
        {
            if (!table.AliceTurn || !table.IsMain) return null;
            if (!cast && table.StackCount == 0)
            {
                cast = true;
                drawn.Clear();
                return LiveTable.Cast(aura);
            }
            if (!acted && aura.Zone == ZoneType.Battlefield && table.StackCount == 1)
            {
                using var scope = table.Facade.Game.EnterScope();
                if (auraStolen) aura.ChangeController(table.Bob);
                else table.Facade.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Graveyard);
                acted = true;
            }
            return null;
        }, _ => null);

        table.Problems.Should().BeEmpty();
        acted.Should().BeTrue();
        drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(table.Alice);
    }

    // ---- X7, X8: copies (CR 707) ----

    internal static async Task<Permanent> CopyToken(TestGame game, Permanent original)
    {
        Permanent? token = null;
        game.PushSpell(game.Alice, game.Game.CreateCard(game.Alice, "Opt"), new Effect("Copy", async ctx =>
            token = (await TokenFactory.CreateCopiesAsync(original, ctx.Controller!, ctx)).Single()));
        await game.ResolveAsync();
        return token.Should().NotBeNull().And.Subject.As<Permanent>();
    }

    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    [InlineData(Blight)]
    public async Task ATokenCopyOfTheEnchantedPermanent_HasNoneOfTheAurasEffects(string name)
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, name);
        await Cast(game, name, host);

        var token = await CopyToken(game, host);

        AssertPrinted(game, name, token);
        AssertEnchanted(game, name, host);
    }

    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    [InlineData(Blight)]
    public async Task ATokenCopyOfTheAura_HasItsOwnEffect_AndKeepsItWhenTheOriginalLeaves(string name)
    {
        using var game = ThreeSeats();
        var first = Host(game, game.Bob, name);
        var second = Host(game, game.Carol, name);
        var original = await Cast(game, name, first);
        game.Script(game.Alice).QueueFromPile(second);

        var copy = await CopyToken(game, original);

        copy.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(game, name, first);
        AssertEnchanted(game, name, second);
        game.Leave(original, ZoneType.Exile);
        AssertPrinted(game, name, first);
        AssertEnchanted(game, name, second);
    }

    // ---- X9: a fork of the game ----

    [Theory]
    [InlineData(Seas)]
    [InlineData(Claim)]
    [InlineData(Blight)]
    public async Task InAFork_TheEffectFollowsTheForksAura(string name)
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, name);
        var aura = await Cast(game, name, host);

        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkAura = (Permanent)fork.CardMap[aura.InstanceId];
        var forkHost = (Permanent)fork.CardMap[host.InstanceId];
        using (forkGame.EnterScope())
        {
            AssertForked(expected: true);
            forkGame.Services.Zones.MoveCard(forkAura, ZoneType.Battlefield, ZoneType.Graveyard);
            AssertForked(expected: false);
        }
        AssertEnchanted(game, name, host);
        aura.AttachedTo.Should().BeSameAs(host);

        void AssertForked(bool expected)
        {
            if (name == Blight)
            {
                forkHost.GetEffectivePower().Should().Be(expected ? 1 : 2);
                forkGame.Services.Effects.HasRestriction(forkHost, CombatRestriction.CannotBlock).Should().Be(expected);
            }
            else
            {
                CurrentCharacteristics.HasSubtype(forkHost, CardSubtype.Island).Should().Be(expected);
                CurrentCharacteristics.HasSubtype(forkHost, CardSubtype.Mountain).Should().Be(!expected);
            }
        }
    }

    // ---- X10: a player leaves (CR 800.4a) ----

    [Theory]
    [InlineData(Seas, false)]
    [InlineData(Claim, false)]
    [InlineData(Blight, false)]
    [InlineData(Seas, true)]
    [InlineData(Claim, true)]
    [InlineData(Blight, true)]
    public async Task APlayerConcedesAtThreeSeats_TheAuraAndItsEffectAreGone(string name, bool hostOwnerLeaves)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Underground Sea", "Underground Sea"]),
            new(Battlefield: ["Grizzly Bears", "Mountain"]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, name);
        var host = (Permanent)table.In(table.Bob, ZoneType.Battlefield, name == Blight ? "Grizzly Bears" : "Mountain");
        table.PreferTargets.Add(host.InstanceId);
        var before = table.Facade.ContinuousEffects.EffectCount;
        var cast = false;
        var conceded = false;
        int? effectsAttached = null;

        await table.RunAsync(prompt =>
        {
            if (conceded || !table.IsMain || table.StackCount != 0) return null;
            if (!cast && table.AliceTurn) { cast = true; return LiveTable.Cast(aura); }
            if (aura.AttachedTo == host)
            {
                effectsAttached = table.Facade.ContinuousEffects.EffectCount;
                conceded = true;
                _ = table.Facade.ConcedeAsync(hostOwnerLeaves ? table.Bob.Id : table.Alice.Id);
            }
            return null;
        }, _ => null, maxTurns: 2);

        // The departure retires the open priority prompt, so the harness's pass to it is refused (CR 800.4).
        table.Problems.Where(p => !p.Contains("no pending prompt", StringComparison.Ordinal)).Should().BeEmpty();
        conceded.Should().BeTrue();
        effectsAttached.Should().BeGreaterThan(before);
        table.Facade.ContinuousEffects.EffectCount.Should().Be(before);
        if (hostOwnerLeaves)
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
            table.Alice.Zones.Graveyard.GetCards().Should().Contain(aura);
        }
        else
        {
            aura.AttachedTo.Should().BeNull();
            table.Alice.Zones.Battlefield.GetCards().Should().NotContain(aura);
            using var scope = table.Facade.Game.EnterScope();
            CurrentCharacteristics.HasSubtype(host, CardSubtype.Island).Should().BeFalse();
            if (name == Blight) host.GetEffectivePower().Should().Be(2);
        }
    }

    // ---- X11: one board wipe ----

    [Fact]
    public async Task ABoardWipeOfTwoHosts_PutsBothAurasInTheGraveyardAndLeavesNoEffect()
    {
        using var game = ThreeSeats();
        var mountain = On(game, game.Bob, "Mountain");
        var forest = On(game, game.Carol, "Mountain");
        var bears = On(game, game.Bob, "Grizzly Bears");
        var effects = game.Services.Effects.EffectCount;
        var triggers = game.Services.Triggers.RegisteredCount;
        var auras = new[] { await Cast(game, Seas, mountain), await Cast(game, Claim, forest), await Cast(game, Blight, bears) };
        var moves = game.Record<CardMovedEvent>();

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            foreach (var host in new[] { mountain, forest, bears })
                game.Services.Zones.MoveCard(host, ZoneType.Battlefield, ZoneType.Graveyard);
        }
        game.CheckStateBasedActions();

        foreach (var aura in auras)
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
            moves.Should().ContainSingle(m => m.Card == aura);
        }
        game.Services.Effects.EffectCount.Should().Be(effects);
        game.Services.Triggers.RegisteredCount.Should().Be(triggers);
    }

    // ---- performance bound: registrations grow linearly ----

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void RegistrationsScaleWithTheNumberOfAuras(int copies)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Mountain");
        var auras = Enumerable.Range(0, copies).SelectMany(_ => new[] { Seas, Claim, Blight })
            .Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        var services = game.Services;
        var effects = services.Effects.EffectCount;
        var handlers = ((EventBus)services.EventBus).HandlerCount;

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        services.Effects.EffectCount.Should().Be(effects + 4 * copies, "Blight registers two, each land Aura one");

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Exile);
        services.Effects.EffectCount.Should().Be(effects);
        ((EventBus)services.EventBus).HandlerCount.Should().Be(handlers);
    }
}
