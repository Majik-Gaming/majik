using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Exercises payment choices, declined help, and the spell's resolution in the same cast.")]
public sealed class TotalCostKeywordsInAGameTests
{
    [Theory]
    [ProvesKeywordMechanism(KeywordEnforcement.TotalCostPayment, "Reverse Engineer", "Improvise")]
    [InlineData("Island", "Island", true)]
    [InlineData("Seat of the Synod", "Forest", false)]
    [InlineData("Seat of the Synod", "Island", false)]
    public async Task ReverseEngineer_OnlyOffersDistinctPayersForGenericAndBlue(
        string firstLand, string secondLand, bool payable)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var card = PutDefinition(game, "Reverse Engineer");
        game.Place(caster, firstLand);
        game.Place(caster, secondLand);
        var count = firstLand == "Seat of the Synod" && secondLand == "Island" ? 2 : 3;
        var artifacts = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(caster, "Ornithopter")).ToArray();

        KeywordLines.Offer(game, caster).CastableCardIds.Contains(card.InstanceId).Should().Be(payable);
        if (!payable)
        {
            artifacts.Should().OnlyContain(artifact => !artifact.IsTapped);
            return;
        }

        for (var i = 0; i < 3; i++) game.Place(caster, "Forest", ZoneType.Library);
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(artifacts);
            return options;
        });
        (await game.CastAsync(caster, card)).Should().BeTrue();
        artifacts.Should().OnlyContain(artifact => artifact.IsTapped);
        await game.ResolveAsync();
        caster.Zones.Hand.GetCards().Should().HaveCount(3);
    }

    [Theory]
    [ProvesKeywordMechanism(KeywordEnforcement.TotalCostPayment, "Out of Bounds", "Assist")]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task OutOfBounds_OneHelperMakesManaFirst_AndMayDecline(int seats, bool contributes)
    {
        using var game = Table.New(atLeast: seats, deck: ScenarioKit.Library);
        var caster = game.Alice;
        var helper = game.Players[^1];
        var card = PutDefinition(game, "Out of Bounds");
        var casterLand = (Permanent)game.Place(caster, "Island");
        var helperLands = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(helper, "Forest")).ToArray();
        var target = await TargetSpellAsync(game, game.Bob);
        var casterAgent = new PaymentAgent(game.Script(caster), helper);
        game.SetAgent(caster, casterAgent);
        var helperAgent = new PaymentAgent(game.Script(helper), null);
        helperAgent.Numbers.Enqueue(3); // CR 702.132a: make mana before the caster.
        helperAgent.Numbers.Enqueue(contributes ? 3 : 0);
        game.SetAgent(helper, helperAgent);
        game.Script(helper).QueueMana(request =>
        {
            casterLand.IsTapped.Should().BeFalse();
            return request.AnswerFrom(helperLands);
        });
        game.Script(caster).QueueMana(request =>
        {
            helperLands.Should().OnlyContain(land => land.IsTapped);
            return request.AnswerFrom([casterLand]);
        });

        KeywordLines.Offer(game, caster).CastableCardIds.Should().Contain(card.InstanceId);
        (await game.CastAsync(caster, card, target)).Should().Be(contributes);
        casterLand.IsTapped.Should().Be(contributes);
        helperLands.All(land => land.IsTapped).Should().Be(contributes);
        helper.ManaPool.IsEmpty.Should().BeTrue();
        if (!contributes)
        {
            card.Zone.Should().Be(ZoneType.Hand);
            game.Services.Stack.GetAll().Should().Contain(target);
            return;
        }

        var spell = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;
        spell.TotalManaSpentThisCast.Should().Be(4);
        await game.ResolveAsync();
        target.Card.Zone.Should().Be(ZoneType.Graveyard);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AssistRoutesTheExistingRemotePromptsToTheSeatThatAnswersThem()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Charging Binox"], Battlefield: ["Forest"]),
            new Seat(Battlefield: Enumerable.Repeat("Wastes", 7).ToArray()), new Seat(), new Seat());
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Charging Binox");
        table.XAnswer = 7;
        table.ChoiceAnswer = prompt => prompt.Label?.StartsWith("Assist: choose", StringComparison.Ordinal) == true
            ? new ChoiceCommand(prompt.ChoiceView!.Kind, [table.Bob.Id])
            : null;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        table.Prompts.SelectMany(prompt => prompt.LegalActions?.CastOptions ?? [])
            .Should().Contain(option => option.CardInstanceId == spell.InstanceId && option.ManaCost == "{7}{G}");
        table.Prompts.Where(prompt => prompt.Label?.StartsWith("Assist:", StringComparison.Ordinal) == true)
            .Select(prompt => prompt.PlayerId).Should().Equal(table.Alice.Id, table.Bob.Id, table.Alice.Id, table.Bob.Id);
        table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(land => land.IsTapped);
        spell.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AssistNeedsTheWholeShortfallFromOneSeatUsingManaThatCanPayForTheSpell()
    {
        using var game = Table.New(atLeast: 4, deck: ScenarioKit.Library);
        var spell = PutDefinition(game, "Out of Bounds");
        game.AddMana(game.Alice, "{U}");
        await TargetSpellAsync(game, game.Bob);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Ancient Ziggurat");
        foreach (var seat in game.Players.Skip(1)) game.Place(seat, "Wastes");

        KeywordLines.Offer(game, game.Alice).CastableCardIds.Should().NotContain(spell.InstanceId);
        game.Place(game.Bob, "Wastes");
        game.Place(game.Bob, "Wastes");
        KeywordLines.Offer(game, game.Alice).CastableCardIds.Should().Contain(spell.InstanceId);
    }

    [Fact]
    public async Task AssistWithNoGenericManaDoesNotAskForAHelper()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Only a coloured price", "{U}", 2, 2).WithKeyword("Assist").Build();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "{U}");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.TotalCostPayment, "Gurmag Angler", "Delve")]
    public async Task GurmagAngler_ExilesOnlyTheSixCardsTheCasterPicks()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var card = game.Place(caster, "Gurmag Angler", ZoneType.Hand);
        game.AddMana(caster, "{B}");
        var fuel = Enumerable.Range(0, 5).Select(_ => game.Place(caster, "Forest", ZoneType.Graveyard)).ToList();
        KeywordLines.Offer(game, caster).CastableCardIds.Should().NotContain(card.InstanceId);
        fuel.Add(game.Place(caster, "Forest", ZoneType.Graveyard));
        var chosen = fuel.ToArray();
        var kept = game.Place(caster, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(fuel.Append(kept));
            return chosen;
        });
        KeywordLines.Offer(game, caster).CastableCardIds.Should().Contain(card.InstanceId);
        (await game.CastAsync(caster, card)).Should().BeTrue();
        chosen.Should().OnlyContain(paid => paid.Zone == ZoneType.Exile);
        kept.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task GurmagAngler_AsksBeforeDelvingACardSacrificedForMana(bool exile, bool token)
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var spell = game.Place(caster, "Gurmag Angler", ZoneType.Hand);
        var source = token ? Majik.Core.Tokens.TokenFactory.CreateTreasure(caster, game.Services.Zones)
            : game.Place(caster, "Lotus Petal");
        var fuel = Enumerable.Range(0, 5).Select(_ => game.Place(caster, "Forest", ZoneType.Graveyard)).ToArray();
        game.AddMana(caster, "{C}");
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(fuel);
            return options;
        });
        game.Script(caster).QueueMana(request => request.AnswerFrom([source]));
        var freshPrompt = false;
        game.Script(caster).QueueChoice(options =>
        {
            freshPrompt = true;
            options.Should().ContainSingle().Which.Should().Be(source);
            source.Zone.Should().Be(ZoneType.Graveyard);
            return exile ? [source] : [];
        });

        KeywordLines.Offer(game, caster).CastableCardIds.Should().Contain(spell.InstanceId);
        (await game.CastAsync(caster, spell)).Should().BeTrue();
        freshPrompt.Should().Be(!token);
        if (!token) source.Zone.Should().Be(exile ? ZoneType.Exile : ZoneType.Graveyard);
        caster.ManaPool.Total.Should().Be(exile ? 1 : 0);
    }

    [Fact]
    public async Task AnArtifactCreatureCannotPayTwiceForOneSpell()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var definition = CardDefinition.Creature("Two tap payments", "{2}{U}", 2, 2)
            .WithKeyword("Improvise").WithKeyword("Convoke").Build();
        var spell = game.Place(caster, DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        var thopter = (Permanent)game.Place(caster, "Ornithopter");
        game.AddMana(caster, "{U}");
        KeywordLines.Offer(game, caster).CastableCardIds.Should().NotContain(spell.InstanceId);
        var artifact = (Permanent)game.Place(caster, "Bonesplitter");
        game.Script(caster).QueueChoice(_ => [artifact]);
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().ContainSingle().Which.Should().Be(thopter);
            return [thopter];
        });
        KeywordLines.Offer(game, caster).CastableCardIds.Should().Contain(spell.InstanceId);
        (await game.CastAsync(caster, spell)).Should().BeTrue();
        (thopter.IsTapped, artifact.IsTapped).Should().Be((true, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImprovisePaysForAnnouncedXWithoutChangingManaValue(bool copyAfterCounter)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var caster = game.Alice;
        var card = PutDefinition(game, "Universal Surveillance");
        var one = (Permanent)game.Place(caster, "Bonesplitter");
        var two = (Permanent)game.Place(caster, "Ornithopter");
        var bounds = new List<int?>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is ChooseNumber number && number.Context.Source == card) bounds.Add(number.Max);
        };
        game.AddMana(caster, "{U}{U}{U}");
        game.Script(caster).QueueX(2);
        game.Script(caster).QueueChoice(_ => [one, two]);

        (await game.CastAsync(caster, card)).Should().BeTrue();
        bounds.Should().Equal(2);
        var spell = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle().Subject;
        (spell.ChosenX, spell.TotalManaSpentThisCast).Should().Be((2, 3));
        SpellManaValue.Of(spell).Should().Be(5);
        (one.IsTapped, two.IsTapped).Should().Be((true, true));
        if (copyAfterCounter)
        {
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
            await game.ResolveAsync();
            card.Zone.Should().Be(ZoneType.Graveyard);
            caster.Zones.Hand.CardsView.Should().BeEmpty();
            using var scope = game.Game.EnterScope();
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, caster);
            var copy = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle().Subject;
            (copy.IsCopy, copy.ChosenX, copy.TotalManaSpentThisCast).Should().Be((true, 2, 0));
        }
        await game.ResolveAsync();
        caster.Zones.Hand.GetCards().Should().HaveCount(2);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Dig Through Time", 2, 7, 6, "{U}{U}")]
    [InlineData("Dig Through Time", 4, 7, 6, "{U}{U}")]
    [InlineData("Stock Up", 2, 5, 0, "{2}{U}")]
    [InlineData("Stock Up", 4, 5, 0, "{2}{U}")]
    public async Task LooksAtThePrintedNumber_AndLetsTheCasterChooseBothCardsAndOrder(
        string name, int seats, int seen, int delved, string mana)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var caster = game.Alice;
        var card = game.Place(caster, name, ZoneType.Hand);
        var fuel = Enumerable.Range(0, delved).Select(_ => game.Place(caster, "Forest", ZoneType.Graveyard)).ToArray();
        var library = caster.Zones.Library.CardsView.ToArray();
        var viewed = library.Take(seen).ToArray();
        var toHand = new[] { viewed[2], viewed[4] };
        var toBottom = viewed.Except(toHand).Reverse().ToArray();
        game.AddMana(caster, mana);
        if (delved != 0) game.Script(caster).QueueChoice(_ => fuel);
        game.Script(caster).QueueLibraryPick(options =>
        {
            options.Should().Equal(viewed);
            return toHand[0];
        });
        game.Script(caster).QueueLibraryPick(options =>
        {
            options.Should().Equal(viewed.Except([toHand[0]]));
            return toHand[1];
        });
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(toBottom);
            return toBottom;
        });

        (await game.CastAsync(caster, card)).Should().BeTrue();
        fuel.Should().OnlyContain(payer => payer.Zone == ZoneType.Exile);
        await game.ResolveAsync();
        caster.Zones.Hand.CardsView.Should().BeEquivalentTo(toHand);
        caster.Zones.Library.CardsView.Should().Equal(library.Skip(seen).Concat(toBottom));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task MagmaticSinkhole_DealsFiveDamageToEitherLegalTargetType(bool planeswalker, int seats)
    {
        using var game = Table.New(atLeast: seats, deck: ScenarioKit.Library);
        var caster = game.Alice;
        var card = game.Place(caster, "Magmatic Sinkhole", ZoneType.Hand);
        var target = planeswalker
            ? game.Place(game.Bob, new Planeswalker("Damage target", "{2}{U}", 8))
            : game.Place(game.Bob, "Wall of Stone");
        var fuel = Enumerable.Range(0, 5).Select(_ => game.Place(caster, "Forest", ZoneType.Graveyard)).ToArray();
        game.AddMana(caster, "{R}");
        game.Script(caster).QueueChoice(_ => fuel);

        (await game.CastAsync(caster, card, target)).Should().BeTrue();
        fuel.Should().OnlyContain(payer => payer.Zone == ZoneType.Exile);
        await game.ResolveAsync();
        if (target is Planeswalker walker) walker.Loyalty.Should().Be(3);
        else ((Creature)target).Damage.Should().Be(5);
    }

    private static ICard PutDefinition(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(row);
        generated.Card.Should().NotBeNull(string.Join("; ", generated.Refusals));
        return game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
    }

    internal static async Task PlayFixtureAsync(LineReading reading, Scene scene, bool omitLine, string name,
        WholeLineFamily reader)
    {
        var keywords = reading.Parameters.Split(';');
        var cost = ManaCost.Zero.AddGenericCost(keywords.Length);
        var definition = CardDefinition.Creature(name, cost.ToBraceString(), 2, 2);
        if (!omitLine)
            foreach (var ability in reader.Define(reading)!.Value)
                definition.WithAbility(ability);
        var card = scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You), ZoneType.Hand);
        await PlayCardAsync(scene.Game, Table.Of(scene.Game), card, cost, keywords, omitLine);
        if (!omitLine) await scene.Game.ResolveAsync();
    }

    internal static async Task PlayCardAsync(TestGame game, Table table, ICard card, ManaCost cost,
        IReadOnlyList<string> keywords, bool omitLine)
    {
        var caster = card.Controller!;
        var plain = cost.WithX(1).HybridResolutions()[0];
        var rest = plain.WithGeneric(plain.Generic - keywords.Count);
        var text = EmbeddedCardRepository.Shared.GetByName(card.Name)?.OracleText;
        var target = text?.Contains("target spell", StringComparison.OrdinalIgnoreCase) == true
            ? await TargetSpellAsync(game, table.Foe) : null;
        game.Place(table.Foe, "Hill Giant");
        game.Place(table.Foe, "Craw Wurm");
        game.Place(table.Foe, "Ornithopter");
        game.Place(table.Foe, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(caster, "Grizzly Bears", ZoneType.Graveyard);
        var payments = new Dictionary<string, ICard>(StringComparer.Ordinal);
        if (keywords.Contains("delve"))
            payments.Add("Delve", game.Place(caster, "Forest", ZoneType.Graveyard));
        if (keywords.Contains("improvise"))
            payments.Add("Improvise", table.Arrive("Bonesplitter"));
        if (keywords.Contains("convoke"))
            payments.Add("Convoke", table.Arrive("Savannah Lions"));
        var helper = keywords.Contains("assist") ? table.Foe : null;
        if (helper is not null)
        {
            game.AddMana(helper, "{1}");
            var volunteer = new PaymentAgent(game.Script(helper), null);
            volunteer.Numbers.Enqueue(1);
            game.SetAgent(helper, volunteer);
        }
        if (omitLine && card is Card concrete)
            foreach (var marker in card.Abilities.OfType<KeywordAbility>()
                .Where(marker => keywords.Contains(marker.Keyword.ToLowerInvariant())).ToArray())
                concrete.RemoveAbility(marker);
        KeywordLines.Give(game, caster, rest.ToBraceString());
        var agent = new PaymentAgent(game.Script(caster), helper, payments);
        if (cost.HasX) agent.Numbers.Enqueue(1);
        game.SetAgent(caster, agent);
        (await game.CastAsync(caster, card, target is null ? [] : [target])).Should().BeTrue($"{card.Name} can pay {rest}");
        game.SetAgent(caster, game.Script(caster));
        game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card);
        caster.ManaPool.IsEmpty.Should().BeTrue();
        if (helper is not null) helper.ManaPool.IsEmpty.Should().BeTrue();
        foreach (var (keyword, payer) in payments)
        {
            if (keyword == "Delve") payer.Zone.Should().Be(ZoneType.Exile);
            else ((Permanent)payer).IsTapped.Should().BeTrue();
        }
        if (table.Variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            var original = game.Services.Stack.GetAll().OfType<Spell>().Single(s => s.Card == card);
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, table.Foe);
            var copied = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.IsCopy).Subject;
            copied.ChosenX.Should().Be(original.ChosenX);
            copied.TotalManaSpentThisCast.Should().Be(0);
        }
    }

    private static async Task<Spell> TargetSpellAsync(TestGame game, Player player)
    {
        var opt = game.Place(player, "Opt", ZoneType.Hand);
        game.AddMana(player, "{U}");
        (await game.CastAsync(player, opt)).Should().BeTrue();
        return game.Services.Stack.GetAll().OfType<Spell>().Single(spell => spell.Card == opt);
    }

    private sealed class PaymentAgent(ScriptedAgent script, Player? helper,
        IReadOnlyDictionary<string, ICard>? payers = null) : StubAgent, IPlayerAgent
    {
        internal Queue<int> Numbers { get; } = new();

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct = default) =>
            script.ChoosePriorityActionAsync(context, ct);

        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct = default) =>
            Task.FromResult(Numbers.TryDequeue(out var number) ? number : context.SuggestedActivationX ?? 1);

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct)
        {
            if (request.Candidates.FirstOrDefault() is Player)
                return Task.FromResult<IReadOnlyList<object>>(helper is not null && request.Candidates.Contains(helper) ? [helper] : []);
            return request.PaysPartOfTotal?.Kind.Keyword is { } keyword && payers?.TryGetValue(keyword, out var payer) == true
                ? Task.FromResult<IReadOnlyList<object>>([payer])
                : script.ChooseAsync(context, request, ct);
        }

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([.. request.LegalCandidates.Take(request.MinTargets)]);

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext context, PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
