using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

public sealed class TokensTogetherInAGameTests
{
    [Theory]
    [InlineData("create a 1/1 white Bird creature token with flying and vigilance and a 2/2 green Wolf creature token")]
    [InlineData("create a 1/1 green Snake creature token with \"When this token dies, create a 1/1 black Rat creature token.\" and a Treasure token")]
    [InlineData("create a 1/1 green Pest creature token with \"When this token dies, you gain 1 life.\" and a Treasure token")]
    public void TheReaderKeepsKeywordConjunctionsAndQuotedPunctuationInTheirOwnClause(string words)
    {
        var grammar = Grammar.Engine.Start();
        var creation = grammar.Read<EffectDef.CreateTokensTogether>(NodeKind.Effect, new Phrase(words));

        creation.Should().NotBeNull();
        creation!.Parts.Count.Should().Be(2);
        grammar.Render(NodeKind.Effect, creation).Should().Be(words);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WurmcoilMakesOneBatchOfArtifactCreatures(bool fourSeats, bool doubleTokens)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var wurmcoil = game.Place(game.Alice, "Wurmcoil Engine");
        var fireweaver = game.Place(game.Alice, "Reckless Fireweaver");
        var watch = CardDefinition.Enchantment("Artifact entry witness", "{1}")
            .WithAbility(new TriggeredAbilityDef(
                new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Artifact), OneOrMore: true),
                new EffectDef.GainLife(QuantityDef.Of(1))))
            .Build();
        var groupedWatcher = game.Place(game.Alice, DefinitionBuild.Build(watch, game.Alice));
        game.Place(game.Alice, "Genesis Chamber");
        var warden = game.Place(game.Bob, "Soul Warden");
        if (doubleTokens) game.Place(game.Alice, "Parallel Lives");
        game.SetTurn(game.Alice);
        var moves = game.Record<CardMovedEvent>();
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        var life = game.Bob.LifeTotal;

        game.Leave(wurmcoil, ZoneType.Graveyard);
        await game.ResolveAsync();

        var count = doubleTokens ? 4 : 2;
        var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard.Name == "Phyrexian Wurm Token").ToArray();
        arrivals.Should().HaveCount(count);
        var batch = arrivals[0].Simultaneous;
        batch.Should().NotBeNull();
        arrivals.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, batch));
        var wurms = arrivals.Select(move => move.ArrivedCard).OfType<Creature>().ToArray();
        wurms.Should().HaveCount(count).And.OnlyContain(wurm => wurm.HasType(CardType.Artifact));
        wurms.Count(CombatAbilities.HasDeathtouch).Should().Be(count / 2);
        wurms.Count(CombatAbilities.HasLifelink).Should().Be(count / 2);
        moves.Should().NotContain(move => move.ArrivedCard.Name == "Myr Token");
        triggers.Count(trigger => trigger.Ability.Source == fireweaver).Should().Be(count);
        triggers.Count(trigger => trigger.Ability.Source == groupedWatcher).Should().Be(1);
        triggers.Count(trigger => trigger.Ability.Source == warden).Should().Be(count);
        game.Bob.LifeTotal.Should().Be(life);
    }

    [Theory]
    [InlineData(false, 0, 2)]
    [InlineData(false, 1, 1)]
    [InlineData(true, 0, 2)]
    [InlineData(true, 1, 1)]
    public async Task TheCreatorOrdersEffectsThatChangeTheWholeCreation(bool fourSeats, int order, int foods)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        game.Place(game.Alice, "Parallel Lives");
        game.Place(game.Alice, "Peregrin Took");
        var spell = game.Place(game.Alice, "Bestial Menace", ZoneType.Hand);
        game.AddMana(game.Alice, "3GG");
        game.Script(game.Alice).QueueReplacementOrder(order);
        var moves = game.Record<CardMovedEvent>();

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        var created = moves.Where(move => move.ToZone == ZoneType.Battlefield).ToArray();
        created.Select(move => move.ArrivedCard.Name).Should().Equal(
            new[] { "Snake Token", "Snake Token", "Wolf Token", "Wolf Token", "Elephant Token", "Elephant Token" }
                .Concat(Enumerable.Repeat("Food Token", foods)));
        var batch = created[0].Simultaneous;
        batch.Should().NotBeNull();
        created.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, batch));
    }

    [Fact]
    public async Task EachTokenCopyOfADoublerDoublesTheNextCreationOnce()
    {
        using var game = new TestGame();
        var donor = (Permanent)game.Place(game.Alice, "Adrix and Nev, Twincasters");
        var context = ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null);

        var copies = await TokenFactory.CreateCopiesAsync(donor, game.Alice, context,
            except: new CopyExceptions(RemoveSupertypes: [CardSupertype.Legendary]));

        copies.Should().HaveCount(2, "the original doubles the instruction to make one copy");
        game.Leave(donor, ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        await TokenFactory.CreatePredefinedAsync(PredefinedToken.Food, game.Alice, 1, context, entersTapped: false);
        moves.Count(move => move.ToZone == ZoneType.Battlefield && move.ArrivedCard.Name == "Food Token")
            .Should().Be(4, "each remaining copy doubles that creation once");
    }

    [Fact]
    public async Task BotForecastUsesTheXAnnouncedForFarmerCottonsWholeCreation()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Parallel Lives");
        var farmer = game.Place(game.Alice, "Farmer Cotton", ZoneType.Hand);
        game.AddMana(game.Alice, "2GW");
        game.Script(game.Alice).QueueX(2);
        var forecasts = new List<double?>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(firing =>
        {
            if (firing.Ability.Source is ICard source && source.Name == farmer.Name)
                forecasts.Add(TokenTriggerValue.Of(firing.Ability));
        });

        (await game.CastAsync(game.Alice, farmer)).Should().BeTrue();
        await game.ResolveAsync();

        forecasts.Should().Equal(12);
    }

    [Theory]
    [InlineData("Big Score", "3R", "Treasure Token", 2)]
    [InlineData("Unexpected Windfall", "2RR", "Treasure Token", 2)]
    [InlineData("Hordeling Outburst", "1RR", "Goblin Token", 3)]
    public async Task PreviouslySequentialSpellCreatesTheCountInOneMove(string name, string mana, string token, int count)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Forest", "Forest"]));
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        var moves = game.Record<CardMovedEvent>();

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.ArrivedCard.Name == token).ToArray();
        arrivals.Should().HaveCount(count);
        arrivals[0].Simultaneous.Should().NotBeNull();
        arrivals.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, arrivals[0].Simultaneous));
    }

    [Fact]
    public async Task ABoardWipeMakesTheTwoWurmsTogetherAfterTheWipe()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var wurmcoil = game.Place(game.Alice, "Wurmcoil Engine");
        var other = game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Wrath of God", ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "2WW");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        var departures = moves.Where(move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard).ToArray();
        departures.Select(move => move.Card).Should().BeEquivalentTo(new[] { wurmcoil, other });
        departures[0].Simultaneous.Should().NotBeNull();
        departures[1].Simultaneous.Should().BeSameAs(departures[0].Simultaneous);
        var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield).ToArray();
        arrivals.Should().HaveCount(2).And.OnlyContain(move => move.ArrivedCard.HasType(CardType.Artifact));
        arrivals[0].Simultaneous.Should().NotBeNull().And.NotBeSameAs(departures[0].Simultaneous);
        arrivals[1].Simultaneous.Should().BeSameAs(arrivals[0].Simultaneous);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneCreationReplacesOnceAndBuildsEachEntrantOnce(int count)
    {
        using var game = new TestGame();
        var passes = 0;
        var minted = 0;
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (creation, _) => { passes++; return creation; }));
        IEnumerable<IAbility> Observe(Permanent card, Player player)
        {
            minted++;
            return [];
        }

        var bear = new TokenFactory.TokenSpec(2, 2, [CardSubtype.Bear], Abilities: Observe);
        var wolf = new TokenFactory.TokenSpec(2, 2, [CardSubtype.Wolf], Abilities: Observe);
        await TokenFactory.CreateTogetherAsync(game.Alice, [new(bear, count / 2), new(wolf, count - count / 2)],
            new(game.Alice, null, null, []));

        passes.Should().Be(count > 0 ? 1 : 0);
        minted.Should().Be(count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TenDoublersApplyOnceWithoutAnOrderQuestion(int count)
    {
        using var game = new TestGame();
        for (var i = 0; i < 5; i++)
        {
            game.Place(game.Alice, "Anointed Procession");
            game.Place(game.Alice, "Parallel Lives");
        }
        var questions = 0;
        game.Services.Replacements.OrderChooser = (_, _) => { questions++; return 0; };
        var spec = new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier]);
        var intent = new TokenCreationIntent(game.Alice, spec, count);
        var result = game.Services.Replacements.Apply(intent);

        result!.Additional.Should().BeEmpty();
        result.Count.Should().Be(count * 1024);
        questions.Should().Be(0);
    }

    [Fact]
    public async Task APerTokenAdditionUsesTheWholeCountAndPreservesEntryStatus()
    {
        using var game = new TestGame();
        var extra = new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 1, 1, ManaColor.Green,
            Seq.Of(CardSubtype.Squirrel), default);
        var replacement = CardDefinition.Enchantment("Additional tokens witness", "{1}")
            .WithAbility(new TokenCreationReplacementDef(TokenCreationWording.UnderYourControl,
                Extra: extra, PerMatchingToken: true)).Build();
        game.Place(game.Alice, DefinitionBuild.Build(replacement, game.Alice));

        var moves = game.Record<CardMovedEvent>();
        await TokenFactory.CreateTogetherAsync(game.Alice,
            [new(TokenFactory.PredefinedSpec(PredefinedToken.Treasure), 2, EntersTapped: true),
                new(new TokenFactory.TokenSpec(2, 2, [CardSubtype.Bear]), 1)], new(game.Alice, null, null, []));

        var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield).ToArray();
        arrivals.Select(move => move.ArrivedCard.Name).Should().Equal(
            "Treasure Token", "Treasure Token", "Bear Token", "Squirrel Token", "Squirrel Token", "Squirrel Token");
        arrivals.Select(move => ((Permanent)move.ArrivedCard).IsTapped).Should().Equal(true, true, false, false, true, true);
        arrivals[0].Simultaneous.Should().NotBeNull();
        arrivals.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, arrivals[0].Simultaneous));
    }

    [Fact]
    public void OrderDoesNotMatterWhenBothOrdersCreateTheSameTokens()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Peregrin Took");
        game.Place(game.Alice, "Queen Allenal of Ruadach");
        var questions = 0;
        game.Services.Replacements.OrderChooser = (_, _) => { questions++; return 0; };
        var spec = new TokenFactory.TokenSpec(2, 2, [CardSubtype.Bear]);

        var result = game.Services.Replacements.Apply(new TokenCreationIntent(game.Alice, spec, 1));

        result!.Additional.Select(part => part.Spec.Name).Should().BeEquivalentTo(new[] { "Food Token", "Soldier Token" });
        questions.Should().Be(0);
    }

    [Fact]
    public async Task InvestigatingTwiceMakesTwoSeparateDoubledCreations()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Parallel Lives");
        var moves = game.Record<CardMovedEvent>();
        var actions = game.Record<KeywordActionEvent>();

        await new CreatePredefinedTokenEffect(PredefinedToken.Clue, 2, investigate: true)
            .ExecuteAsync(new(game.Alice, null, null, []));

        actions.Should().HaveCount(2);
        var creations = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.ArrivedCard.Name == "Clue Token")
            .GroupBy(move => move.Simultaneous).ToArray();
        creations.Should().HaveCount(2).And.OnlyContain(creation => creation.Key != null && creation.Count() == 2);
    }

    [Fact]
    public async Task ATokenInAGroupEntersWithItsNumberedKeyword()
    {
        using var game = new TestGame();
        const string words = "create a 1/1 green Phyrexian Snake creature token with toxic 1 and a 2/2 green Wolf creature token";
        var grammar = Grammar.Engine.Start();
        var effect = grammar.Read<EffectDef.CreateTokensTogether>(NodeKind.Effect, new Phrase(words));
        effect.Should().NotBeNull();
        grammar.Render(NodeKind.Effect, effect!).Should().Be(words);
        var moves = game.Record<CardMovedEvent>();

        await effect!.Resolve(new EffectContext(new(game.Alice, null, null, []), card: null));

        moves.Should().HaveCount(2);
        moves[0].Simultaneous.Should().NotBeNull().And.BeSameAs(moves[1].Simultaneous);
        moves[0].ArrivedCard.Abilities.OfType<KeywordAbility>().Should().Contain(
            ability => ability.Keyword == ToxicFamily.Keyword && ability.Arg == 1);
    }

    [Fact]
    public async Task InvestigateLetsItsPlayerOrderBothCreations()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Parallel Lives");
        game.Place(game.Alice, "Peregrin Took");
        game.Script(game.Alice).QueueReplacementOrder(1);
        game.Script(game.Alice).QueueReplacementOrder(0);
        var moves = game.Record<CardMovedEvent>();
        var actions = game.Record<KeywordActionEvent>();

        await new CreatePredefinedTokenEffect(PredefinedToken.Clue, 2, investigate: true)
            .ExecuteAsync(new(game.Alice, null, null, []));

        actions.Should().HaveCount(2);
        var batches = moves.Where(move => move.ToZone == ZoneType.Battlefield).GroupBy(move => move.Simultaneous).ToArray();
        batches.Should().HaveCount(2);
        batches.Select(batch => batch.Count(move => move.ArrivedCard.Name == "Food Token")).Should().Equal(1, 2);
        actions.Select(action => string.Join(", ", action.Objects.Select(card => card.Name))).Should().Equal(
            batches.Select(batch => string.Join(", ", batch.Select(move => move.ArrivedCard.Name))));
    }

    [Fact]
    public async Task AnOpponentCreatingTheTokenUsesTheirOwnReplacement()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Parallel Lives");
        game.Place(game.Bob, "Peregrin Took");
        var target = game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Beast Within", ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        var moves = game.Record<CardMovedEvent>();

        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield).ToArray();
        arrivals.Select(move => move.ArrivedCard.Name).Should().Equal("Beast Token", "Food Token");
        arrivals.Should().OnlyContain(move => move.ArrivedCard.Controller == game.Bob);
        arrivals[0].Simultaneous.Should().NotBeNull();
        arrivals[1].Simultaneous.Should().BeSameAs(arrivals[0].Simultaneous);
    }

    [Theory]
    [InlineData("Get Lost", "1W")]
    [InlineData("Dragon Fodder", "1R")]
    [InlineData("Krenko's Command", "1R")]
    public async Task ASpellThatMakesTwoTokensIsOneCreation(string name, string mana)
    {
        using var game = new TestGame();
        var victim = game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Peregrin Took");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetTurn(game.Alice);
        var moves = game.Record<CardMovedEvent>();

        (await (name == "Get Lost" ? game.CastAsync(game.Alice, spell, victim) : game.CastAsync(game.Alice, spell))).Should().BeTrue();
        await game.ResolveAsync();

        ShouldBeOneCreationWithOneFood(moves);
    }

    [Theory]
    [InlineData("Eternal Student", "1B", ZoneType.Graveyard)]
    [InlineData("Heron-Blessed Geist", "3W", ZoneType.Graveyard)]
    [InlineData("Mother Bear", "3GG", ZoneType.Graveyard)]
    [InlineData("Nearheath Chaplain", "2W", ZoneType.Graveyard)]
    [InlineData("Suspicious Shambler", "4BB", ZoneType.Graveyard)]
    [InlineData("Treasure Vault", "4", ZoneType.Battlefield)]
    public async Task AnActivationThatMakesTwoTokensIsOneCreation(string name, string mana, ZoneType zone)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Peregrin Took");
        game.Place(game.Alice, "Leyline of Sanctity"); // Heron-Blessed Geist asks for an enchantment.
        var source = game.Place(game.Alice, name, zone);
        game.AddMana(game.Alice, mana);
        game.SetTurn(game.Alice);
        var moves = game.Record<CardMovedEvent>();
        if (name == "Treasure Vault") game.Script(game.Alice).QueueX(2);

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<IActivatedAbility>().Last())).Should().BeTrue();
        await game.ResolveAsync();

        ShouldBeOneCreationWithOneFood(moves);
    }

    private static void ShouldBeOneCreationWithOneFood(IEnumerable<CardMovedEvent> moves)
    {
        var made = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        made.Should().HaveCount(3);
        made.Count(move => move.ArrivedCard.Name == "Food Token").Should().Be(1);
        made.Select(move => move.Simultaneous).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
    }

    [Fact]
    public void AChoiceCountsKindsWithOneNameTogether()
    {
        using var game = new TestGame();
        var wurm = new TokenFactory.TokenSpec(3, 3, [CardSubtype.Wurm]);
        IReplaceableEvent creation = new TokenCreationIntent(game.Alice, wurm, 1)
        {
            Additional = [new(wurm with { Keywords = ["Lifelink"] }, 1), new(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Bird]), 1)],
        };

        creation.Outcome.Should().Be("2 Wurm Tokens and 1 Bird Token are created");
    }

    [Fact]
    public void EffectOnlyMultipliersStartApplyingWhenAnotherReplacementCreatesTheTokens()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Parallel Lives");
        var spec = new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier]);
        var creation = new TokenCreationIntent(game.Alice, spec, 1) { ByEffect = false };

        game.Services.Replacements.Apply(creation)!.Count.Should().Be(1);

        game.Place(game.Alice, "Adrix and Nev, Twincasters");
        game.Services.Replacements.Apply(creation)!.Count.Should().Be(4);
    }

    [Fact]
    public void AOneKindIntentAllocatesTheSameAsItsOriginalShape()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var spec = new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier]);
        object? held = null;
        var baseline = AllocationMeasurement.MeasureBytes(() => held = new OriginalIntent(player, spec, 100));
        var measured = AllocationMeasurement.MeasureBytes(() => held = new TokenCreationIntent(player, spec, 100));
        measured.AtMost(baseline.RequireClean());
        ((TokenCreationIntent)held!).TotalCount.Should().Be(100);
    }

    private sealed record OriginalIntent(Player Player, TokenFactory.TokenSpec Spec, int Count);
}
