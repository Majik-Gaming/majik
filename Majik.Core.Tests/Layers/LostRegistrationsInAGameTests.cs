using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

/// <summary>
/// CR 604.1, 611.3a, 613.1f — what a permanent's static ability put into the game's rule stores, or made
/// as a rule-changing effect, contributes nothing while the permanent has lost that ability, and applies
/// again as soon as it has it back. What a resolved spell or ability made is its own (CR 611.2).
/// </summary>
public sealed partial class LostRegistrationsInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static ContinuousEffect Lose(TestGame game, Permanent permanent)
    {
        var effect = AbilityEffects.LoseAll(permanent);
        using (game.Game.EnterScope()) game.Services.Effects.Register(effect);
        return effect;
    }

    private static void End(TestGame game, ContinuousEffect effect)
    {
        using (game.Game.EnterScope()) game.Services.Effects.Unregister(effect);
    }

    private static bool Read(TestGame game, Func<bool> query)
    {
        using var scope = game.Game.EnterScope();
        return query();
    }

    private static void EndOfTurn(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Effects.ExpireEndOfTurn();
    }

    // Bob's Merfolk Trickster resolves on target: it loses all abilities until end of turn.
    private static async Task TricksterAsync(TestGame game, Permanent target)
    {
        var trickster = game.Place(game.Bob, "Merfolk Trickster", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        game.Script(game.Bob).QueueTargets([target]);
        Assert.True(await game.CastAsync(game.Bob, trickster));
        await game.ResolveAsync();
        Assert.True(target.IsTapped, "the Trickster's trigger resolved on it");
    }

    private static async Task<bool> FlashBackAsync(TestGame game, Player player)
    {
        for (var i = 0; i < 2; i++) game.Place(player, "Island", ZoneType.Library);
        for (var i = 0; i < 2; i++) game.Place(player, "Forest", ZoneType.Hand);
        var looting = game.Place(player, "Faithless Looting", ZoneType.Graveyard);
        game.AddMana(player, "2R");
        var cast = await game.ActAsync(player, new PriorityAction.CastSpell(looting, [],
            AlternativeCost: new Majik.Core.Costs.FlashbackAlternativeCost(ManaCost.Parse("{2}{R}"))));
        await game.ResolveAsync();
        return cast;
    }

    [Fact]
    public async Task DrannithMagistrate_ThatLosesAllAbilities_LetsAnOpponentCastFromTheGraveyard_UntilItHasThemBack()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        Assert.False(await FlashBackAsync(game, game.Bob));

        await TricksterAsync(game, magistrate);
        Assert.True(await FlashBackAsync(game, game.Bob));

        EndOfTurn(game);
        Assert.False(await FlashBackAsync(game, game.Bob));
    }

    [Fact]
    public async Task TwoMagistrates_TheRestrictionHoldsWhileEitherHasItsAbility()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var first = Put(game, game.Alice, "Drannith Magistrate");
        var second = Put(game, game.Alice, "Drannith Magistrate");
        Lose(game, first);
        Assert.True(Read(game, () => CastingRestrictions.MustCastFromHand(game.Bob)));
        Assert.False(await FlashBackAsync(game, game.Bob));
        Lose(game, second);
        Assert.True(await FlashBackAsync(game, game.Bob));
    }

    [Fact]
    public async Task MeddlingMage_ThatLosesAllAbilities_LetsTheNamedCardBeCast_UntilItHasThemBack()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        game.Script(game.Alice).QueueCardName("Grizzly Bears");
        var mage = (Permanent)await game.EnterAsync(game.Alice, "Meddling Mage");

        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Bob, "1G");
        Assert.False(await game.CastAsync(game.Bob, bears));

        await TricksterAsync(game, mage);
        game.AddMana(game.Bob, "1G");
        Assert.True(await game.CastAsync(game.Bob, bears));
        await game.ResolveAsync();

        EndOfTurn(game);
        var more = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Bob, "1G");
        Assert.False(await game.CastAsync(game.Bob, more), "the name was not chosen again (CR 607.2)");
    }

    // Each row: a card and the question the casting validator asks while it is on the battlefield.
    public static TheoryData<string> CastingRows() => new()
    {
        "Teferi, Time Raveler", "Drannith Magistrate", "Ethersworn Canonist", "Eidolon of Rhetoric",
        "Voice of Victory", "Void Winnower", "Gaddock Teeg", "Grafdigger's Cage", "Meddling Mage", "Sanctum Prelate",
    };

    private static bool Restricts(string name, TestGame game)
    {
        var bob = game.Bob;
        return name switch
        {
            "Teferi, Time Raveler" => CastingRestrictions.MustCastAtSorcerySpeed(bob),
            "Drannith Magistrate" => CastingRestrictions.MustCastFromHand(bob),
            "Ethersworn Canonist" => CastingRestrictions.IsRestrictedByCanonistNonartifact(bob),
            "Eidolon of Rhetoric" => CastingRestrictions.IsAtSpellsPerTurnCap(bob),
            "Voice of Victory" => CastingRestrictions.CannotCastAnySpell(bob),
            "Void Winnower" => CastingRestrictions.CannotCastEvenManaValueSpell(bob),
            "Gaddock Teeg" => CastingRestrictions.IsNoncreatureManaValueAtLeastBlocked(4)
                && CastingRestrictions.IsNoncreatureXCostBlocked(),
            "Grafdigger's Cage" => CastingRestrictions.IsCastFromZoneGloballyBlocked(ZoneType.Graveyard),
            "Meddling Mage" => CastingRestrictions.IsCardNameBlocked("Grizzly Bears"),
            "Sanctum Prelate" => CastingRestrictions.IsNoncreatureManaValueBlocked(2),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }

    [Theory]
    [MemberData(nameof(CastingRows))]
    public async Task ACastingRestriction_IsGoneWhileItsSourceHasNoAbilities(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope())
        {
            CastingRestrictions.RecordSpellCast(game.Bob);
            CastingRestrictions.RecordNonartifactSpellCast(game.Bob);
        }
        game.Script(game.Alice).QueueCardName("Grizzly Bears");
        if (name == "Sanctum Prelate") game.Script(game.Alice).QueueChoiceIndex(2);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        Assert.True(Read(game, () => Restricts(name, game)), "it restricts");

        var lose = Lose(game, source);
        Assert.False(Read(game, () => Restricts(name, game)), "it has no abilities");

        End(game, lose);
        Assert.True(Read(game, () => Restricts(name, game)), "it has them back");
    }

    [Fact]
    public async Task ARestrictionOfAResolvedAbility_StaysWhenItsSourceLosesAllAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) CastingRestrictions.AddNoncreatureSpellRestriction(game.Bob);
        Lose(game, bears);
        Assert.True(Read(game, () => CastingRestrictions.CannotCastNoncreatureSpell(game.Bob)));
        await Task.CompletedTask;
    }

    // ---- blocking and attacking

    private static string? Check(TestGame game, Permanent attacker, Permanent blocker)
    {
        using var scope = game.Game.EnterScope();
        var request = new BlockRequest(game.Bob, [attacker],
            CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects),
            game.Services.Effects, game.Services.AttackRestrictions);
        return request.Check(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));
    }

    [Theory]
    [InlineData("Signal Pest", "Grizzly Bears")]
    [InlineData("Steel Leaf Champion", "Grizzly Bears")]
    [InlineData("Juggernaut", "Wall of Stone")]
    public async Task APrintedBlockingRestriction_IsGoneWhileItsSourceHasNoAbilities(string name, string blockerName)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var attacker = (Permanent)await game.EnterAsync(game.Alice, name);
        var blocker = Put(game, game.Bob, blockerName);
        Assert.NotNull(Check(game, attacker, blocker));

        var lose = Lose(game, attacker);
        Assert.Null(Check(game, attacker, blocker));

        var resolved = RuleEffects.Cant(CombatRestriction.CannotBeBlocked, attacker);
        using (game.Game.EnterScope()) game.Services.Effects.Register(resolved);
        Assert.NotNull(Check(game, attacker, blocker));
        End(game, resolved);
        End(game, lose);
        Assert.NotNull(Check(game, attacker, blocker));
    }

    public static TheoryData<string> CombatRows() => new()
    {
        "Ensnaring Bridge", "Hazoret the Fervent", "Ketramose, the New Dawn", "Lovestruck Beast // Heart's Desire",
        "Void Winnower",
    };

    [Theory]
    [MemberData(nameof(CombatRows))]
    public async Task APrintedAttackOrBlockRestriction_IsGoneWhileItsSourceHasNoAbilities(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        // Hazoret is held back by two cards in hand. The Bridge stops a creature of power above the cards in its
        // controller's hand, the Winnower an opponent's creature of even mana value; the others stop themselves.
        if (name == "Hazoret the Fervent")
            for (var i = 0; i < 2; i++) game.Place(game.Alice, "Forest", ZoneType.Hand);
        var stopped = name switch
        {
            "Ensnaring Bridge" => Put(game, game.Alice, "Grizzly Bears"),
            "Void Winnower" => Put(game, game.Bob, "Grizzly Bears"),
            _ => source,
        };
        var restriction = name == "Void Winnower" ? CombatRestriction.CannotBlock : CombatRestriction.CannotAttack;
        Assert.True(Read(game, () => game.Services.Effects.HasRestriction(stopped, restriction)));

        var lose = Lose(game, source);
        Assert.False(Read(game, () => game.Services.Effects.HasRestriction(stopped, restriction)));

        End(game, lose);
        Assert.True(Read(game, () => game.Services.Effects.HasRestriction(stopped, restriction)));
    }

    [Fact]
    public async Task BoundInGold_ThatLosesAllAbilities_FreesTheCreature()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var gold = game.Place(game.Alice, "Bound in Gold", ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, gold, bears));
        await game.ResolveAsync();
        var aura = (Permanent)gold;
        Assert.True(Read(game, () => game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotAttack)));

        var lose = Lose(game, aura);
        Assert.False(Read(game, () => game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotAttack)));

        End(game, lose);
        Assert.True(Read(game, () => game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotAttack)));
    }

    // ---- copies, control changes and a copied game

    [Fact]
    public async Task ACopyOfABlankMagistrate_RestrictsOnItsOwn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var original = Put(game, game.Alice, "Drannith Magistrate");
        Permanent token;
        using (game.Game.EnterScope())
            token = Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();

        var lose = Lose(game, original);
        Assert.True(Read(game, () => CastingRestrictions.MustCastFromHand(game.Bob)), "the copy has the ability");
        var both = Lose(game, token);
        Assert.False(Read(game, () => CastingRestrictions.MustCastFromHand(game.Bob)));
        End(game, lose);
        Assert.True(Read(game, () => CastingRestrictions.MustCastFromHand(game.Bob)));
        End(game, both);
    }

    [Fact]
    public async Task ABlankMagistrateUnderAnotherController_RestrictsThatPlayersOpponentsOnceItHasItsAbility()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        var lose = Lose(game, magistrate);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(magistrate, game.Bob));
        await game.ResolveAsync();
        foreach (var player in new[] { game.Alice, game.Bob, game.Carol })
            Assert.False(Read(game, () => CastingRestrictions.MustCastFromHand(player)));

        End(game, lose);
        Assert.True(Read(game, () => CastingRestrictions.MustCastFromHand(game.Alice)));
        Assert.False(Read(game, () => CastingRestrictions.MustCastFromHand(game.Bob)));
        Assert.True(Read(game, () => CastingRestrictions.MustCastFromHand(game.Carol)));
    }

    [Theory]
    [InlineData("Drannith Magistrate")]
    [InlineData("Ensnaring Bridge")]
    public async Task ACopiedGame_ReadsItsOwnSources_AndLeavesTheLiveOneAlone(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var lose = Lose(game, source);
        bool Restricts(Majik.Core.Game.GameServices services, Player bob, Permanent creature) => name == "Ensnaring Bridge"
            ? services.Effects.HasRestriction(creature, CombatRestriction.CannotAttack)
            : CastingRestrictions.MustCastFromHand(bob);
        Assert.False(Read(game, () => Restricts(game.Services, game.Bob, bears)));

        using (var copy = new Majik.Core.Tests.Simulation.GameCopy(game))
        {
            var bob = copy.Of(game.Bob);
            var copied = copy.Of(bears);
            using (copy.Game.EnterScope())
            {
                Assert.False(Restricts(copy.Services, bob, copied), "blank in the copy too");
                var taken = copy.Services.Effects.RegisteredEffects
                    .Single(e => DefinedEffects.RemovesAllAbilities(e));
                copy.Services.Effects.Unregister(taken);
                Assert.True(Restricts(copy.Services, bob, copied), "the copy's source has its ability back");
            }
        }

        Assert.False(Read(game, () => Restricts(game.Services, game.Bob, bears)), "the live game is untouched");
        End(game, lose);
        Assert.True(Read(game, () => Restricts(game.Services, game.Bob, bears)));
    }
    [Fact]
    public void RepeatedReadsOfAnUnchangedBoard_WorkOutTheLossOnce()
    {
        using var game = new TestGame();
        var sources = Enumerable.Range(0, 50).Select(_ => Put(game, game.Alice, "Drannith Magistrate")).ToList();
        foreach (var source in sources.Take(10)) Lose(game, source);
        using var scope = game.Game.EnterScope();
        bool Ask()
        {
            var lost = 0;
            foreach (var source in sources) if (source.HasLostItsOwnAbilities) lost++;
            return lost == 10;
        }
        Assert.True(Ask());

        var before = GC.GetAllocatedBytesForCurrentThread();
        var same = true;
        for (var i = 0; i < 100; i++) same &= Ask();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(same);
        // 5,000 reads of one generation: a removal-order pass per read would allocate far more.
        Assert.True(allocated < 1024, $"{allocated} bytes");
    }

}
