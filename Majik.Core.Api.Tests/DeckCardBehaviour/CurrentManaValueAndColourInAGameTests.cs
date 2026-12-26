using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CurrentManaValueAndColourInAGameTests
{
    [Theory]
    [InlineData(2, "Memnite", ZoneType.Graveyard)]
    [InlineData(4, "Memnite", ZoneType.Graveyard)]
    [InlineData(2, "Hill Giant", ZoneType.Battlefield)]
    [InlineData(4, "Hill Giant", ZoneType.Battlefield)]
    public async Task FatalPushUsesTheManaValueOfTheCopiedCreature(int seats, string modelName, ZoneType expectedZone)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var model = game.Place(game.Bob, modelName);
        var clone = await CopyCreature(game, game.Bob, model);

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Fatal Push", "B", clone);

        clone.Zone.Should().Be(expectedZone);
        model.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task PyroblastDestroysAPermanentThatIsNowBlue(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = changedColour
            ? await GiveAllColours(game, "Memnite")
            : await CopyWithMirror(game, "Lord of Atlantis");

        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(1);
        await CastAndResolve(game, game.Alice, "Pyroblast", "R", target);

        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SnuffOutCannotTargetACreatureThatIsNowBlack(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = changedColour
            ? await GiveAllColours(game, "Memnite")
            : await CopyCreature(game, game.Bob, game.Place(game.Bob, "Child of Night"));

        game.SetTurn(game.Alice);
        var snuffOut = game.Place(game.Alice, "Snuff Out", ZoneType.Hand);
        game.AddMana(game.Alice, "3B");
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates?.Take(1).ToArray() ?? [];
        (await game.CastAsync(game.Alice, snuffOut)).Should().BeFalse();

        target.Zone.Should().Be(ZoneType.Battlefield);
        snuffOut.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task DevourerOfDestinyCanExileAPermanentThatGainedColour(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = changedColour
            ? await GiveAllColours(game, "Memnite")
            : await CopyWithMirror(game, "Grizzly Bears");

        game.SetTurn(game.Alice);
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates is { } offered
            ? offered.OrderByDescending(c => ReferenceEquals(c, target)).Take(1).ToArray()
            : [];
        await CastAndResolve(game, game.Alice, "Devourer of Destiny", "5CC");

        target.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FatalPushTreatsXAsZeroAfterTheSpellResolves(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);

        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueX(3);
        var ballista = (Permanent)await CastAndResolve(game, game.Bob, "Walking Ballista", "6");
        ballista.GetEffectivePower().Should().Be(3);

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Fatal Push", "B", ballista);
        ballista.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FatalPushReadsTheFaceDownObjectsCost(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);

        var model = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Shivan Dragon", ZoneType.Library);
        await CastAndResolve(game, game.Alice, "Reality Shift", "1U", model);
        var hidden = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single();
        hidden.IsFaceDown.Should().BeTrue();

        await CastAndResolve(game, game.Alice, "Fatal Push", "B", hidden);
        hidden.Zone.Should().Be(ZoneType.Graveyard);
        hidden.Name.Should().Be("Shivan Dragon");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FatalPushReadsTheCopiedCostOfAToken(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var model = game.Place(game.Bob, "Hill Giant");

        game.SetTurn(game.Bob);
        await CastAndResolve(game, game.Bob, "Cackling Counterpart", "1UU", model);
        var token = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Fatal Push", "B", token);
        token.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AbruptDecayTargetsACreatureWithACopiedLowManaValue(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var copy = await CopyCreature(game, game.Bob, game.Place(game.Bob, "Memnite"));

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Abrupt Decay", "BG", copy);
        copy.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RitualOfSootSweepsACopyWithLowManaValue(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var clone = await CopyCreature(game, game.Bob, game.Place(game.Bob, "Memnite"));
        var giant = game.Place(game.Bob, "Hill Giant");

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Ritual of Soot", "2BB");

        clone.Zone.Should().Be(ZoneType.Graveyard);
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CelestialPurgeTargetsAPermanentThatIsNowRed(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = changedColour
            ? await GiveAllColours(game, "Memnite")
            : await CopyWithMirror(game, "Hill Giant");

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Celestial Purge", "1W", target);
        target.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task HibernationReturnsPermanentsThatAreNowGreen(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = changedColour
            ? await GiveAllColours(game, "Memnite")
            : await CopyCreature(game, game.Bob, game.Place(game.Bob, "Grizzly Bears"));

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Hibernation", "2U");
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IsolateReadsTheTransformedPermanentsFrontFaceManaValue(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var delver = (Permanent)game.Place(game.Bob, "Delver of Secrets");
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueYesNo(true);
        await game.BeginStepAsync(StepStateType.Upkeep);
        delver.GetEffectiveName().Should().Be("Insectile Aberration");

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Isolate", "W", delver);
        delver.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnarchyDestroysPermanentsThatAreNowWhite(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = changedColour
            ? await GiveAllColours(game, "Memnite")
            : await CopyCreature(game, game.Bob, game.Place(game.Bob, "Silvercoat Lion"));

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Anarchy", "2RR");
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CagedSunBoostsCreaturesThatAreNowGreen(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = (Permanent)(changedColour
            ? await GiveAllColours(game, "Memnite")
            : await CopyCreature(game, game.Bob, game.Place(game.Bob, "Grizzly Bears")));
        var originalPower = target.GetEffectivePower();

        game.Script(game.Bob).QueueChoice(_ => [ManaColor.Green]);
        await CastAndResolve(game, game.Bob, "Caged Sun", "6");

        target.GetEffectivePower().Should().Be(originalPower + 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SoulShatterUsesTheGreatestCurrentManaValue(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        // The shared edict can be played in the harness while this printing is refused by admission.
        using var game = new TestGame();
        var clone = await CopyCreature(game, game.Bob, game.Place(game.Bob, "Memnite"));
        var bears = game.Place(game.Bob, "Grizzly Bears");

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Soul Shatter", "2B");

        bears.Zone.Should().Be(ZoneType.Graveyard);
        clone.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PrismaticEndingComparesItsColoursSpentToTheCopiedManaValue(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        // Play the shared Converge effect while this printing is still refused by admission.
        using var game = new TestGame();
        var clone = await CopyCreature(game, game.Bob, game.Place(game.Bob, "Memnite"));

        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueX(0);
        await CastAndResolve(game, game.Alice, "Prismatic Ending", "W", clone);

        clone.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task ADepartedCopyKeepsItsLastManaValueAndColoursUnderItsOldReference()
    {
        using var game = new TestGame(playersGame: true);
        var clone = (Permanent)await CopyCreature(game, game.Bob, game.Place(game.Bob, "Grizzly Bears"));
        var departed = clone.Ref;

        game.SetTurn(game.Alice);
        await CastAndResolve(game, game.Alice, "Unsummon", "U", clone);

        clone.Zone.Should().Be(ZoneType.Hand);
        CurrentCharacteristics.ManaValue(clone).Should().Be(4);
        CurrentCharacteristics.Colors(clone).Should().Equal(ManaColor.Blue);
        CurrentCharacteristics.ManaValue(clone, departed).Should().Be(2);
        CurrentCharacteristics.Colors(clone, departed).Should().Equal(ManaColor.Green);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task EldraziTempleSpendsItsRestrictedManaOnlyOnACurrentlyColourlessEldrazi(int seats, bool changedColour)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        // Eldrazi Displacer is a fixture for the Temple's restricted mana ability.
        using var game = new TestGame(bob: new(Deck: ["Eldrazi Temple"]));
        var displacer = game.Place(game.Bob, "Eldrazi Displacer");
        var source = (Permanent)(changedColour
            ? displacer
            : await CopyCreature(game, game.Bob, displacer));
        if (changedColour)
        {
            game.SetTurn(game.Bob);
            await CastAndResolve(game, game.Bob, "Leyline of the Guildpact", "GGGG");
        }

        var temple = game.Bob.Zones.Library.GetCards().Single();
        game.Place(game.Bob, temple, ZoneType.Battlefield);
        var restrictedMana = temple.Abilities.OfType<IManaAbility>().Single(a => a.SpendRestriction is not null);
        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(temple, restrictedMana))).Should().BeTrue();
        game.AddMana(game.Bob, "C");
        var target = game.Place(game.Alice, "Memnite");
        var oldTarget = target.Ref;

        game.Bob.ManaPool.Colorless.Should().Be(3);
        source.GetEffectiveColors().Count.Should().Be(changedColour ? 5 : 0);
        var blink = source.EffectiveAbilities.OfType<IActivatedAbility>().Single();
        (await game.ActivateAsync(game.Bob, blink, target)).Should().Be(!changedColour);
        await game.ResolveAsync();
        (target.Ref != oldTarget).Should().Be(!changedColour);
    }

    // CR 608.2b, 608.2h: the target is another object's copy by the time the spell resolves.
    [Theory]
    [InlineData(2, "Snuff Out", "3B", "Child of Night", ZoneType.Battlefield)]
    [InlineData(4, "Snuff Out", "3B", "Memnite", ZoneType.Graveyard)]
    [InlineData(2, "Fatal Push", "B", "Memnite", ZoneType.Graveyard)]
    [InlineData(4, "Fatal Push", "B", "Hill Giant", ZoneType.Battlefield)]
    [InlineData(2, "Pyroblast", "R", "Grizzly Bears", ZoneType.Battlefield)]
    [InlineData(4, "Pyroblast", "R", "Lord of Atlantis", ZoneType.Graveyard)]
    [InlineData(2, "Devourer of Destiny", "5CC", "Memnite", ZoneType.Battlefield)]
    [InlineData(4, "Devourer of Destiny", "5CC", "Grizzly Bears", ZoneType.Exile)]
    public async Task ATargetThatBecomesACopyInResponseIsReadAsItIsThen(
        int seats, string name, string mana, string becomes, ZoneType expectedZone)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var target = (Permanent)game.Place(game.Bob, "Impossible Man");
        var model = game.Place(game.Alice, becomes);
        if (name == "Pyroblast") game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).OtherTargets = _ => [target];
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        game.AddMana(game.Bob, "2U");
        (await game.ActivateAsync(game.Bob, target.Abilities.OfType<IActivatedAbility>().Single(), model)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(expectedZone);
    }

    // CR 202.3e: a spell's announced X counts.
    [Theory]
    [InlineData(2, 4, ZoneType.Graveyard)]
    [InlineData(4, 4, ZoneType.Graveyard)]
    [InlineData(2, 3, ZoneType.Battlefield)]
    public async Task SanctumOfUginCountsTheAnnouncedXOfTheSpell(int seats, int x, ZoneType expectedZone)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Reality Smasher"]), playersGame: true);
        var sanctum = game.Place(game.Alice, "Sanctum of Ugin");
        game.Script(game.Alice).QueueX(x);
        game.Script(game.Alice).QueueYesNo(true);

        await CastAndResolve(game, game.Alice, "Walking Ballista", (2 * x).ToString(System.Globalization.CultureInfo.InvariantCulture));

        sanctum.Zone.Should().Be(expectedZone);
    }

    // CR 700.5, 707.2: the copied mana cost has the symbols, and the copying card's own has none here.
    [Theory]
    [InlineData(2, "Heliod, Sun-Crowned", "Kor Firewalker")]
    [InlineData(4, "Heliod, Sun-Crowned", "Kor Firewalker")]
    [InlineData(2, "Klothys, God of Destiny", "Boggart Ram-Gang")]
    [InlineData(4, "Klothys, God of Destiny", "Boggart Ram-Gang")]
    public async Task DevotionCountsTheSymbolsOfTheCopiedManaCost(int seats, string god, string modelName)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var devoted = (Permanent)game.Place(game.Alice, god);
        var model = game.Place(game.Alice, modelName);
        devoted.IsEffectivelyCreature().Should().BeFalse();

        var copy = await CopyCreature(game, game.Alice, model);
        devoted.IsEffectivelyCreature().Should().BeTrue();

        game.Leave(copy, ZoneType.Graveyard);
        devoted.IsEffectivelyCreature().Should().BeFalse();
    }

    // CR 601.2f, 707.2.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NyxbornBehemothCountsTheManaValueOfACopiedEnchantment(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        await CopyWithMirror(game, "Leyline of the Guildpact");
        var behemoth = await CastAndResolve(game, game.Bob, "Nyxborn Behemoth", "6GG");
        behemoth.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACostNamesACopyByItsCurrentColour(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        var clone = await CopyCreature(game, game.Bob, game.Place(game.Bob, "Silvercoat Lion"));

        Majik.Core.Costs.PermanentNoun.Parse("white creature")!.Matches(clone).Should().BeTrue();
        Majik.Core.Costs.PermanentNoun.Parse("blue creature")!.Matches(clone).Should().BeFalse();
        new Majik.Core.Costs.TapWhiteCreaturesAdditionalCost(1).EligibleToTap(game.Bob).Should().Contain((Permanent)clone);
    }

    // CR 202.3b: the copy of a back face has mana value 0, the back face itself its front's.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfABackFaceHasManaValueZero(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var delver = (Permanent)game.Place(game.Bob, "Delver of Secrets");
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueYesNo(true);
        await game.BeginStepAsync(StepStateType.Upkeep);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueFromPile(delver);
        var clone = await CastAndResolve(game, game.Bob, "Clone", "3U");
        ((Permanent)clone).GetEffectiveName().Should().Be("Insectile Aberration");

        CurrentCharacteristics.ManaValue(delver).Should().Be(1);
        CurrentCharacteristics.ManaValue(clone).Should().Be(0);
        Majik.Core.Api.StateSnapshotter.CharacteristicsOf(clone).ManaValue.Should().Be(0);
    }

    // CR 202.3d-e: outside the battlefield a card answers for itself.
    [Fact]
    public async Task ACardOutsideTheBattlefieldKeepsItsOwnManaValueAndColours()
    {
        using var game = new TestGame(playersGame: true);
        foreach (var (name, manaValue, colours) in new (string, int, ManaColor[])[]
            {
                ("Fire // Ice", 4, [ManaColor.Red, ManaColor.Blue]), ("Bonecrusher Giant", 3, [ManaColor.Red]),
                ("Malakir Rebirth", 1, [ManaColor.Black]), ("Walking Ballista", 0, []), ("Dryad Arbor", 0, [ManaColor.Green]),
            })
        {
            foreach (var zone in new[] { ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard, ZoneType.Exile })
            {
                var card = game.Place(game.Alice, name, zone);
                CurrentCharacteristics.ManaValue(card).Should().Be(manaValue, $"{name} in {zone}");
                CurrentCharacteristics.Colors(card).Should().BeEquivalentTo(colours, $"{name} in {zone}");
            }
        }

        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        game.AddMana(game.Alice, "6");
        game.Script(game.Alice).QueueX(3);
        (await game.CastAsync(game.Alice, ballista)).Should().BeTrue();
        CurrentCharacteristics.ManaValue(ballista).Should().Be(6);
        await game.ResolveAsync();
        CurrentCharacteristics.ManaValue(ballista).Should().Be(0);
    }

    private static async Task<ICard> GiveAllColours(TestGame game, string targetName)
    {
        game.SetTurn(game.Bob);
        var target = game.Place(game.Bob, targetName);
        await CastAndResolve(game, game.Bob, "Leyline of the Guildpact", "GGGG");
        return target;
    }

    private static async Task<ICard> CopyWithMirror(TestGame game, string modelName)
    {
        game.SetTurn(game.Bob);
        var model = game.Place(game.Bob, modelName);
        var mirror = game.Place(game.Bob, "Mirage Mirror");
        game.AddMana(game.Bob, "2");
        var ability = mirror.Abilities.OfType<IActivatedAbility>().Single();
        (await game.ActivateAsync(game.Bob, ability, model)).Should().BeTrue();
        await game.ResolveAsync();
        ((Permanent)mirror).GetEffectiveName().Should().Be(modelName);
        return mirror;
    }

    private static async Task<ICard> CopyCreature(TestGame game, Player player, ICard model)
    {
        game.SetTurn(player);
        game.Script(player).QueueFromPile(model);
        var clone = await CastAndResolve(game, player, "Clone", "3U");
        ((Permanent)clone).GetEffectiveName().Should().Be(model.Name);
        return clone;
    }

    private static async Task<ICard> CastAndResolve(
        TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        (await game.CastAsync(player, spell, targets)).Should().BeTrue();
        await game.ResolveAsync();
        return spell;
    }
}
