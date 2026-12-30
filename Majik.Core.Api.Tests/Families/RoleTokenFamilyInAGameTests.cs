using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #4942 — the Role tokens (CR 111.10j to 111.10r, 303.7) as one family in
/// real games: each is a colorless Aura Role enchantment token created
/// attached to a creature, with the ability its rule quotes; a player's newer
/// Role on a permanent replaces their older one (CR 704.5z); a Role is not
/// created attached to something it can't enchant (CR 303.4i) and goes when
/// its creature does (CR 704.5m, 111.7). The theories run over every Role of
/// <see cref="PredefinedToken.All"/>, so one cannot be added without them.
/// </summary>
[OwnCardRows("The Role tokens' own abilities, one Role for each controller, copies and timing, which no printed-line game checks.")]
public sealed class RoleTokenFamilyInAGameTests
{
    public static TheoryData<string> Roles()
    {
        var data = new TheoryData<string>();
        foreach (var token in PredefinedToken.All.Where(t => t.IsAura)) data.Add(token.Name);
        return data;
    }

    [Fact]
    public void TheRolesAreTheSevenOfTheRules()
    {
        PredefinedToken.All.Where(t => t.IsAura).Select(t => t.TokenName)
            .Should().Equal("Cursed", "Monster", "Royal", "Sorcerer", "Virtuous", "Wicked", "Young Hero");
        PredefinedToken.NotImplemented.Should().BeEmpty("every predefined token of CR 111.10 is made");
    }

    // ── what it is, and what it does to its creature ────────────────────

    /// <summary>Grizzly Bears (2/2) with the Role: the Role's own
    /// characteristics through the facade, and the creature's power and
    /// toughness under it.</summary>
    [Theory]
    [MemberData(nameof(Roles))]
    public async Task CreatedAttachedToACreature_ItIsThatRole(string name)
    {
        var role = PredefinedToken.Named(name);
        var t = LiveTable.Create(new Seat(Hand: ["Plains"], Battlefield: ["Grizzly Bears"]), new Seat());
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        Permanent? made = null;
        CardSnapshotDto? seen = null, host = null;

        await t.RunAsync(t.InMain(
            () =>
            {
                made = Create(role, t.Alice, bears, t.Facade.Zones).Single();
                return PlayPlains(t);
            },
            () =>
            {
                seen = Snapshot(t, made!);
                host = Snapshot(t, bears);
                return null;
            }));

        t.Problems.Should().BeEmpty();
        seen!.Name.Should().Be(role.TokenName, $"CR {role.Rule}: it is named {role.TokenName}");
        seen.Types.Should().Equal("Enchantment");
        seen.Subtypes.Should().Equal("Aura", "Role");
        seen.Colors.Should().BeEmpty();
        seen.Supertypes.Should().BeEmpty();
        seen.ManaCost.Should().BeEmpty("a token has no mana cost (CR 111.3)");
        seen.ManaValue.Should().Be(0);
        made!.IsToken.Should().BeTrue();
        made.Controller.Should().Be(t.Alice);
        made.Owner.Should().Be(t.Alice, "the player who creates a token is its owner (CR 111.2)");
        made.AttachedTo.Should().Be(bears, "it is created attached to that creature");
        made.Zone.Should().Be(ZoneType.Battlefield);
        (host!.Power, host.Toughness).Should().Be(ExpectedSizeOfBears(role), $"CR {role.Rule}");
        if (role == PredefinedToken.MonsterRole) host.Keywords.Should().Contain("Trample");
        else host.Keywords.Should().NotContain("Trample");
        // The snapshot lists ward with the keywords no engine row proves (#3963); ARoyal_HasWardOne plays it.
        if (role == PredefinedToken.RoyalRole)
            (host.Keywords ?? []).Concat(host.UnprovenKeywords ?? []).Should().Contain("Ward 1");
    }

    /// <summary>A 2/2 with the Role and no other enchantment on its side.</summary>
    private static (int?, int?) ExpectedSizeOfBears(PredefinedToken role) =>
        role == PredefinedToken.CursedRole ? (1, 1)
        : role == PredefinedToken.YoungHeroRole ? (2, 2)
        : (3, 3);

    /// <summary>CR 111.10j — the Cursed Role sets the base: a 6/6 is a 1/1,
    /// and a +1/+1 counter still counts (CR 613.4b, 613.4c).</summary>
    [Fact]
    public async Task ACursedCreature_HasBasePowerAndToughnessOneOne()
    {
        using var game = new TestGame();
        var dreadmaw = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        using (game.Game.EnterScope())
        {
            Create(PredefinedToken.CursedRole, game.Bob, dreadmaw, game.Services.Zones).Should().ContainSingle();
            Majik.Core.Services.CountersService.Add(dreadmaw, Majik.Core.Counters.CounterType.PlusOnePlusOne, 1, null);
        }
        await game.ResolveAsync();

        (dreadmaw.GetEffectivePower(), dreadmaw.GetEffectiveToughness()).Should().Be((2, 2));
        dreadmaw.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 111.10p — "for each enchantment you control" counts the
    /// enchantments of the Role's controller, the Role among them.</summary>
    [Theory]
    [InlineData(true, 5, 5)] // Alice's Role on her Bears: the Role and her two Leylines
    [InlineData(false, 3, 3)] // Bob's Role on Alice's Bears: only Bob's Role
    public async Task AVirtuousCreature_GetsPlusOnePlusOneForEachEnchantmentOfTheRolesController(
        bool alicesRole, int power, int toughness)
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Leyline of Sanctity");
        game.Place(game.Alice, "Leyline of the Void");
        using (game.Game.EnterScope())
            Create(PredefinedToken.VirtuousRole, alicesRole ? game.Alice : game.Bob, bears, game.Services.Zones).Should().ContainSingle();
        await game.ResolveAsync();

        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((power, toughness));
    }

    /// <summary>CR 111.10k, 702.19b — the Monster's trample: blocked by a 1/1,
    /// the 3/3 assigns the rest to the player.</summary>
    [Fact]
    public async Task AMonster_Tramples()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Memnite"]));
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        Create(PredefinedToken.MonsterRole, t.Alice, bears, t.Facade.Zones).Should().ContainSingle();
        t.Attack.Add(bears.InstanceId);
        t.Blocks.Add((t.In(t.Bob, ZoneType.Battlefield, "Memnite").InstanceId, bears.InstanceId));

        await t.RunAsync(_ => null);

        t.Problems.Should().BeEmpty();
        t.Bob.LifeTotal.Should().Be(18, "3 power, 1 to the blocker and 2 trampled over");
    }

    /// <summary>CR 111.10m, 702.21a — the Royal's ward {1}: a spell that
    /// targets the creature is countered unless its controller pays {1}.</summary>
    [Theory]
    [InlineData(1, true)] // one Mountain casts the Bolt and cannot pay: countered
    [InlineData(2, false)] // a second Mountain pays the ward: the 3/3 takes 3
    public async Task ARoyal_HasWardOne(int mountains, bool survives)
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt"], Battlefield: Enumerable.Repeat("Mountain", mountains).ToArray()),
            new Seat(Battlefield: ["Grizzly Bears"]));
        var bears = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        Create(PredefinedToken.RoyalRole, t.Bob, bears, t.Facade.Zones).Should().ContainSingle();
        t.PreferTargets.Add(bears.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Lightning Bolt"))));

        t.Problems.Should().BeEmpty();
        t.Alice.Zones.Graveyard.GetCards().Should().Contain(c => c.Name == "Lightning Bolt");
        (bears.Zone == ZoneType.Battlefield).Should().Be(survives);
        t.Bob.LifeTotal.Should().Be(20);
    }

    /// <summary>CR 111.10n — the Sorcerer's "Whenever this creature attacks,
    /// scry 1": its controller is shown the top card and puts it on the bottom.</summary>
    [Fact]
    public async Task ASorcerer_ScriesWhenItAttacks()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"], Library: ["Forest", "Island", "Island"]), new Seat());
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        Create(PredefinedToken.SorcererRole, t.Alice, bears, t.Facade.Zones).Should().ContainSingle();
        t.Attack.Add(bears.InstanceId);

        await t.RunAsync(_ => null);

        t.Problems.Should().BeEmpty();
        t.Prompts.Where(p => p.ScryView is { Count: > 0 }).Should().ContainSingle("it attacked once")
            .Which.ScryView.Should().ContainSingle("scry 1");
        t.Bob.LifeTotal.Should().Be(17);
    }

    /// <summary>CR 111.10r — the Young Hero's "Whenever this creature attacks,
    /// if its toughness is 3 or less, put a +1/+1 counter on it": a creature
    /// of toughness 2 or 3 grows as it attacks, one of toughness 6 does not
    /// (CR 603.4).</summary>
    [Theory]
    [InlineData("Grizzly Bears", 1, 3)] // 2/2: a counter, 3 damage
    [InlineData("Hill Giant", 1, 4)] // 3/3: a counter, 4 damage
    [InlineData("Colossal Dreadmaw", 0, 6)] // 6/6: none
    public async Task AYoungHero_GrowsWhenItAttacksWithToughnessThreeOrLess(string creature, int counters, int damage)
    {
        var t = LiveTable.Create(new Seat(Battlefield: [creature]), new Seat());
        var hero = (Permanent)t.In(t.Alice, ZoneType.Battlefield, creature);
        Create(PredefinedToken.YoungHeroRole, t.Alice, hero, t.Facade.Zones).Should().ContainSingle();
        t.Attack.Add(hero.InstanceId);

        await t.RunAsync(_ => null);

        t.Problems.Should().BeEmpty();
        hero.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(counters);
        t.Bob.LifeTotal.Should().Be(20 - damage);
    }

    /// <summary>CR 111.10q — the Wicked Role's own trigger: put into a
    /// graveyard from the battlefield (here because its creature died,
    /// CR 704.5m), each opponent of its controller loses 1 life.</summary>
    [Fact]
    public async Task AWickedRolePutIntoAGraveyard_DrainsEachOpponent()
    {
        using var game = new TestGame(carol: new(Deck: ["Forest", "Island"]));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Permanent role;
        using (game.Game.EnterScope())
        {
            role = Create(PredefinedToken.WickedRole, game.Alice, bears, game.Services.Zones).Single();
            game.Services.Zones.MoveCard(bears, ZoneType.Battlefield, ZoneType.Graveyard);
        }
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        Anywhere(game.Players, role).Should().BeFalse("put into the graveyard, the token ceases to exist (CR 111.7)");
        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(19);
        game.Carol.LifeTotal.Should().Be(19, "each opponent loses 1 life");
    }

    // ── under a new controller (CR 109.5, 603.3a) ───────────────────────

    /// <summary>"you" of the ability the Sorcerer grants is whoever controls
    /// the creature as it attacks: Alice takes Bob's Sorcerer with Zealous
    /// Conscripts, and she scries, not Bob.</summary>
    [Fact]
    public async Task AStolenSorcerer_ScriesForItsNewController()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Zealous Conscripts"], Battlefield: ["Kenessos, Priest of Thassa", "Mountain", "Wastes", "Wastes", "Wastes", "Wastes"],
                Library: ["Forest", "Island", "Mountain"], Wastes: 0),
            new Seat(Battlefield: ["Grizzly Bears"], Library: ["Swamp", "Swamp"], Wastes: 0));
        var bears = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        Create(PredefinedToken.SorcererRole, t.Bob, bears, t.Facade.Zones).Should().ContainSingle();
        t.TargetOrder.Enqueue(bears.InstanceId);
        t.Attack.Add(bears.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Zealous Conscripts"))));

        t.Problems.Should().BeEmpty();
        t.Bob.LifeTotal.Should().Be(17, "Alice attacked with it");
        t.Prompts.Where(p => p.ScryView is { Count: > 0 }).Should().ContainSingle()
            .Which.ScryView!.Select(c => c.Name).Should().Equal("Island", "Mountain");
    }

    /// <summary>The player who controlled the Wicked Role as it left controls
    /// its trigger (CR 603.3a, 603.10a): Alice takes Bob's Role, and its
    /// creature is destroyed. Alice's opponent loses the life.</summary>
    [Fact]
    public async Task AStolenWickedRole_DrainsTheOpponentsOfWhoControlledIt()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Zealous Conscripts", "Murder"],
                Battlefield: ["Mountain", "Wastes", "Wastes", "Wastes", "Wastes", "Swamp", "Swamp", "Swamp", "Swamp", "Swamp"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        var bears = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var role = Create(PredefinedToken.WickedRole, t.Bob, bears, t.Facade.Zones).Single();
        t.TargetOrder.Enqueue(role.InstanceId);
        t.TargetOrder.Enqueue(bears.InstanceId);
        Player? controller = null;

        await t.RunAsync(t.InMain(
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Zealous Conscripts")),
            () =>
            {
                controller = role.Controller;
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Murder"));
            }));

        t.Problems.Should().BeEmpty();
        controller.Should().Be(t.Alice, "Zealous Conscripts gained control of the Role");
        bears.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.LifeTotal.Should().Be(20);
        t.Bob.LifeTotal.Should().Be(19, "Bob is the opponent of the player who controlled the Role");
    }

    // ── one Role a player (CR 303.7a, 704.5z) ───────────────────────────

    /// <summary>A player's second Role on a creature puts their first into the
    /// graveyard: the creature has only the newer Role's effect.</summary>
    [Theory]
    [MemberData(nameof(Roles))]
    public async Task ANewerRoleOfTheSamePlayer_ReplacesTheirOlderOne(string name)
    {
        var newer = PredefinedToken.Named(name);
        var older = newer == PredefinedToken.MonsterRole ? PredefinedToken.RoyalRole : PredefinedToken.MonsterRole;
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Permanent first, second;
        using (game.Game.EnterScope())
        {
            first = Create(older, game.Alice, bears, game.Services.Zones).Single();
            second = Create(newer, game.Alice, bears, game.Services.Zones).Single();
        }
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Anywhere(game.Players, first).Should().BeFalse("the Role with the older timestamp is put into the graveyard (CR 704.5z)");
        second.Zone.Should().Be(ZoneType.Battlefield);
        second.AttachedTo.Should().Be(bears);
        bears.Attachments.Should().Equal(second);
        ((int?)bears.GetEffectivePower(), (int?)bears.GetEffectiveToughness()).Should().Be(ExpectedSizeOfBears(newer));
    }

    /// <summary>Roles of different players on one creature both stay: Bob's
    /// Cursed sets the base to 1/1 and Alice's Monster adds +1/+1 and trample.</summary>
    [Fact]
    public async Task RolesOfDifferentPlayers_BothStay()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Permanent hers, his;
        using (game.Game.EnterScope())
        {
            hers = Create(PredefinedToken.MonsterRole, game.Alice, bears, game.Services.Zones).Single();
            his = Create(PredefinedToken.CursedRole, game.Bob, bears, game.Services.Zones).Single();
        }
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        hers.Zone.Should().Be(ZoneType.Battlefield);
        his.Zone.Should().Be(ZoneType.Battlefield);
        his.Controller.Should().Be(game.Bob);
        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2, 2));
    }

    /// <summary>A token doubler makes two Roles on the creature (CR 614.1a);
    /// one stays (CR 704.5z), and a Wicked Role that goes drains.</summary>
    [Theory]
    [MemberData(nameof(Roles))]
    public async Task ADoubledRole_LeavesOne(string name)
    {
        var role = PredefinedToken.Named(name);
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Parallel Lives");
        IReadOnlyList<Permanent> made;
        using (game.Game.EnterScope()) made = Create(role, game.Alice, bears, game.Services.Zones);
        made.Should().HaveCount(2, "twice that many tokens are created");
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        bears.Attachments.Should().ContainSingle().Which.Name.Should().Be(role.TokenName);
        game.Bob.LifeTotal.Should().Be(role == PredefinedToken.WickedRole ? 19 : 20);
    }

    /// <summary>CR 707.2 — a copy of a Role (Copy Enchantment) has the Role's
    /// abilities, and "you" is the copy's controller. Bob's copy of Alice's Role
    /// is the newer of his two on the creature, so his older one goes
    /// (CR 704.5z); hers and the copy both work, and each Wicked one drains the
    /// other player.</summary>
    [Theory]
    [MemberData(nameof(Roles))]
    public async Task ACopyOfARole_HasItsAbilitiesForItsOwnController(string name)
    {
        var role = PredefinedToken.Named(name);
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Permanent hers, older;
        using (game.Game.EnterScope())
        {
            hers = Create(role, game.Alice, bears, game.Services.Zones).Single();
            older = Create(role == PredefinedToken.MonsterRole ? PredefinedToken.RoyalRole : PredefinedToken.MonsterRole,
                game.Bob, bears, game.Services.Zones).Single();
        }
        var copy = (Permanent)game.Place(game.Bob, "Copy Enchantment", ZoneType.Hand);
        game.AddMana(game.Bob, "UUU");
        game.SetTurn(game.Bob);
        // What it enters as a copy of, then the creature an Aura that was not cast enchants (CR 303.4f).
        game.Script(game.Bob).QueueFromPile(hers);
        game.Script(game.Bob).QueueChoice(_ => [bears]);

        (await game.CastAsync(game.Bob, copy)).Should().BeTrue();
        await game.ResolveAsync();

        copy.GetEffectiveName().Should().Be(role.TokenName);
        copy.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Aura, CardSubtype.Role]);
        bears.Attachments.Should().BeEquivalentTo([hers, copy]);
        Anywhere(game.Players, older).Should().BeFalse();
        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be(
            role == PredefinedToken.CursedRole ? (1, 1) : role == PredefinedToken.YoungHeroRole ? (2, 2) : (4, 4),
            "one of each player's");
        var triggers = role == PredefinedToken.RoyalRole || role == PredefinedToken.SorcererRole
            || role == PredefinedToken.YoungHeroRole ? 2 : 0;
        bears.EffectiveAbilities.OfType<Majik.Core.Abilities.TriggeredAbility>().Should().HaveCount(triggers);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(bears, ZoneType.Battlefield, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        var drained = role == PredefinedToken.WickedRole ? 19 : 20;
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((drained, drained));
    }

    // ── what it can be attached to, and leaving ─────────────────────────

    /// <summary>CR 303.4i — attached to an object it can't enchant (a land, or
    /// a creature no longer on the battlefield), the token is not created.</summary>
    [Theory]
    [MemberData(nameof(Roles))]
    public void AttachedToWhatItCannotEnchant_ItIsNotCreated(string name)
    {
        var role = PredefinedToken.Named(name);
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var gone = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(gone, ZoneType.Battlefield, ZoneType.Graveyard);
            Create(role, game.Alice, forest, game.Services.Zones).Should().BeEmpty("enchant creature");
            Create(role, game.Alice, gone, game.Services.Zones).Should().BeEmpty("the creature has left the battlefield");
            TokenFactory.CreatePredefined(role, game.Alice, zones: game.Services.Zones).Should().BeEmpty("a Role is created attached");
        }

        game.Alice.Zones.Battlefield.GetCards().Should().OnlyContain(c => c.Name == "Forest");
    }

    /// <summary>The creature leaves the battlefield: the Role is put into its
    /// owner's graveyard (CR 704.5m) and ceases to exist (CR 111.7).</summary>
    [Theory]
    [MemberData(nameof(Roles))]
    public async Task ItsCreatureBounced_TheRoleCeasesToExist(string name)
    {
        var role = PredefinedToken.Named(name);
        var t = LiveTable.Create(
            new Seat(Hand: ["Boomerang"], Battlefield: ["Island", "Island", "Grizzly Bears"]), new Seat());
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var made = Create(role, t.Alice, bears, t.Facade.Zones).Single();
        t.PreferTargets.Add(bears.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Boomerang"))));

        t.Problems.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Hand);
        Anywhere([t.Alice, t.Bob], made).Should().BeFalse();
        t.Bob.LifeTotal.Should().Be(role == PredefinedToken.WickedRole ? 19 : 20);
    }

    /// <summary>The Role itself is bounced: it ceases to exist (CR 111.7), its
    /// effect ends, and a Wicked Role that was not put into a graveyard drains
    /// no one.</summary>
    [Theory]
    [MemberData(nameof(Roles))]
    public async Task Bounced_ItCeasesToExist_AndItsEffectEnds(string name)
    {
        var role = PredefinedToken.Named(name);
        var t = LiveTable.Create(
            new Seat(Hand: ["Boomerang"], Battlefield: ["Island", "Island", "Grizzly Bears"]), new Seat());
        var bears = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var made = Create(role, t.Alice, bears, t.Facade.Zones).Single();
        t.PreferTargets.Add(made.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Boomerang"))));

        t.Problems.Should().BeEmpty();
        Anywhere([t.Alice, t.Bob], made).Should().BeFalse();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.Attachments.Should().BeEmpty();
        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((2, 2));
        bears.Abilities.OfType<Majik.Core.Abilities.TriggeredAbility>().Should().BeEmpty("the abilities it had from the Role are gone");
        t.Bob.LifeTotal.Should().Be(20);
    }

    // ── the triggers of the cards that create them ──────────────────────

    /// <summary>CR 613.4b — the Cursed Role's 1/1 is the base: a +1/+1
    /// counter and Giant Growth's +3/+3 are added to it, on a 6/6.</summary>
    [Fact]
    public async Task SpitefulHexmage_TheCounterAndThePumpAreAddedToOneOne()
    {
        using var game = new TestGame();
        var dreadmaw = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        using (game.Game.EnterScope())
            Majik.Core.Services.CountersService.Add(dreadmaw, Majik.Core.Counters.CounterType.PlusOnePlusOne, 1, null);
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, growth, dreadmaw)).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).QueueTargets([dreadmaw]);
        game.Enter(game.Alice, "Spiteful Hexmage");
        await game.ResolveAsync();

        dreadmaw.Attachments.Should().ContainSingle().Which.Name.Should().Be("Cursed");
        (dreadmaw.GetEffectivePower(), dreadmaw.GetEffectiveToughness()).Should().Be((5, 5));
    }

    /// <summary>CR 608.2b, 303.4i — the creature the Role was for is gone when
    /// the trigger resolves: its target, or the permanent itself for "attached
    /// to it". No token is created.</summary>
    [Theory]
    [InlineData("Spiteful Hexmage", "Memnite")]
    [InlineData("Redtooth Genealogist", "Memnite")]
    [InlineData("Cursed Courtier", "Cursed Courtier")]
    public async Task TheCreatureLeavesInResponse_NoRoleIsCreated(string card, string bolted)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Memnite");
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        var entering = game.Game.CreateCard(game.Alice, card);
        var victim = bolted == card ? entering
            : game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == bolted);
        if (card != "Cursed Courtier") game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Bob).QueuePriority(new Majik.Core.Players.Agents.PriorityAction.CastSpell(bolt, []));
        game.Script(game.Bob).QueueTargets([victim]);
        var moves = game.Record<Majik.Core.Events.CardMovedEvent>();

        game.Enter(game.Alice, (Card)entering);
        await game.ResolveAsync();

        bolt.Zone.Should().Be(ZoneType.Graveyard);
        victim.Zone.Should().Be(ZoneType.Graveyard);
        moves.Should().NotContain(m => m.Card.Name == "Cursed" || m.Card.Name == "Royal", "no token is created, not even to leave again");
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().NotContain(p => p.IsToken);
    }

    /// <summary>The bot gives a Cursed Role to the creature it costs it least,
    /// and every other Role to the creature it helps most.</summary>
    [Theory]
    [InlineData("Spiteful Hexmage", "Colossal Dreadmaw", "Memnite", "Memnite")]
    [InlineData("Spiteful Hexmage", "Colossal Dreadmaw", null, "Spiteful Hexmage")]
    [InlineData("Redtooth Genealogist", "Colossal Dreadmaw", "Memnite", "Colossal Dreadmaw")]
    public async Task TheBotPicksTheCreatureForTheRole(string card, string first, string? second, string expected)
    {
        using var game = new TestGame();
        game.Place(game.Alice, first);
        if (second is not null) game.Place(game.Alice, second);
        game.SetAgent(game.Alice, new Majik.Core.Players.Agents.HeuristicBotAgent());

        game.Enter(game.Alice, card);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => p.Attachments.Count > 0).Should().ContainSingle()
            .Which.Name.Should().Be(expected);
    }

    // ── helpers ─────────────────────────────────────────────────────────

    private static IReadOnlyList<Permanent> Create(
        PredefinedToken role, Player controller, Permanent host, Majik.Core.Services.ZoneService zones) =>
        TokenFactory.CreatePredefined(role, controller, zones: zones, attachedTo: host);

    private static Majik.Core.Api.Commands.GameCommand PlayPlains(LiveTable t) =>
        new Majik.Core.Api.Commands.PlayLandCommand(t.In(t.Alice, ZoneType.Hand, "Plains").InstanceId);

    private static bool Anywhere(IEnumerable<Player> players, ICard card) =>
        players.Any(p => new[]
        {
            ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Hand, ZoneType.Library, ZoneType.Exile,
        }.Any(z => p.Zones.GetZone(z).GetCards().Contains(card)));

    private static CardSnapshotDto Snapshot(LiveTable t, ICard card) =>
        t.Facade.GetStateFor(t.Alice.Id)!.Players.SelectMany(p => p.Battlefield.Cards)
            .Single(c => c.InstanceId == card.InstanceId);
}
