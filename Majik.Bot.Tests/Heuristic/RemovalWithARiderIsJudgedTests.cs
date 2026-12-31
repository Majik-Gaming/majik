using Majik.Bot.Search;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>A spell that destroys, exiles or damages and then does more ("Destroy target creature. You gain 3 life.", CR 608.2c)
/// is not cast for the second step when only the bot's own permanents are there to lose.</summary>
[Trait("Category", "Guard")]
public sealed class RemovalWithARiderIsJudgedTests
{
    [Fact]
    public void EveryDefinedRemovalWithARider_WithOnlyTheBotsOwnToTake_IsHeld()
    {
        var spells = BotDefinitionCards.InDefinedNamespace()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: EffectDef.Instructions steps }
                && (steps.Steps.Any(TakesAPermanent) || Targeted(steps).Any(change => !change.Helps)))
            .Select(d => d.Name)
            .ToList();

        using var game = WithLibraries();
        foreach (var mine in new[] { "Wind Drake", "Craw Wurm", "Glorious Anthem", "Ornithopter", "Mountain" }) game.Place(game.Alice, mine);
        ((Permanent)game.Alice.Zones.Battlefield.GetCards().First()).Tap();
        var context = game.Context(game.Alice);
        var offered = spells.Where(name => !EmptySpellRule.DoesNothing(context, game.Alice,
            game.Place(game.Alice, name, ZoneType.Hand), free: false)).Order(StringComparer.Ordinal).ToList();

        Assert.True(spells.Count >= 60, $"only {spells.Count} such definitions found");
        // Damage to any target or to a player has the opponent to hit.
        offered.RemoveAll(name => NoneOrNoneNeeded(game, name, out var pool) || pool.Contains(game.Bob));
        Assert.True(offered.Count == 0, "Offered with only the bot's own to take: " + string.Join(", ", offered));
    }

    // Every ordinary cast, both bots: a defined spell whose first target takes a harm, rider or not.
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryDefinedHarm_WithOnlyTheBotsOwnToTake_IsProposedByNeitherBot()
    {
        var spells = BotDefinitionCards.InDefinedNamespace()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: { } effect } && HarmsTheFirstTarget(effect))
            .Select(d => d.Name)
            .Order(StringComparer.Ordinal)
            .ToList();
        var filter = CardFilter.Current;
        if (!filter.IsActive) Assert.True(spells.Count >= 150, $"only {spells.Count} such definitions found");

        var offered = new List<string>();
        foreach (var name in spells.Where(filter.Lists))
        {
            using var game = new TestGame();
            foreach (var mine in new[] { "Wind Drake", "Craw Wurm", "Glorious Anthem", "Ornithopter" }) game.Place(game.Alice, mine);
            foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" })
                for (var i = 0; i < 4; i++) game.Place(game.Alice, land);
            game.SetTurn(game.Alice);
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            var context = game.Context(game.Alice);
            if (context.SpellDefinitions!(card, game.Alice) is not { TargetRequests.Count: > 0 } definition) continue;
            // An "up to" harm reaches no side when it takes nothing, and words that name the bot's own leave no choice.
            var first = definition.TargetRequests[0];
            if (first.MinTargets == 0 || first.Spec.Description.Contains("you control", StringComparison.OrdinalIgnoreCase)) continue;
            var pool = TargetEvaluator.Pool(definition.TargetRequests[0].Spec, context,
                new TargetChooser(game.Alice, card, SourceIsSpell: true));
            // An opponent to hit, or no legal target at all (CR 601.2c).
            if (pool.Count == 0 || pool.Contains(game.Bob)) continue;

            var engine = await new HeuristicBotAgent().ChoosePriorityActionAsync(context);
            // Suspend is a special action with no target. The later cast from exile is judged when it is offered (CR 702.62a).
            if (engine is PriorityAction.CastSpell { AlternativeCost: not SuspendAlternativeCost } cast
                && ReferenceEquals(cast.Card, card)) offered.Add($"engine bot: {name}");
            if (LegalActionEnumerator.ForPriority(context, game.Alice).OfType<PriorityAction.CastSpell>()
                    .Any(c => ReferenceEquals(c.Card, card) && c.AlternativeCost is not SuspendAlternativeCost))
                offered.Add($"client bot: {name}");
        }
        Assert.True(offered.Count == 0, "Offered with only the bot's own to take: " + string.Join(", ", offered));
    }

    [Fact]
    public async Task StormStillNeedsAWorthwhileTargetAfterOtherSpells()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        game.Place(alice, "Hill Giant");
        for (var i = 0; i < 2; i++)
        {
            var earlier = game.Place(alice, "Lotus Petal", ZoneType.Hand);
            Assert.True(await game.CastAsync(alice, earlier));
            await game.ResolveAsync();
        }

        var spell = game.Place(alice, "Scattershot", ZoneType.Hand);
        game.AddMana(alice, "2R");
        bool Offered() => LegalActionEnumerator.ForPriority(game.Context(alice), alice)
            .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, spell));

        Assert.False(Offered());
        game.Place(game.Bob, "Grizzly Bears");
        Assert.True(Offered());
    }

    [Theory]
    [InlineData("Ornithopter", true, false)]
    [InlineData("Ornithopter", false, true)]
    [InlineData("Craw Wurm", true, true)]
    public void BothBotsPriceTheFreeCastUsingOnlyThePublicPosition(string target, bool hasLibrary, bool worthwhile)
    {
        using var game = new TestGame();
        game.Place(game.Bob, target);
        if (hasLibrary) game.Place(game.Bob, "Forest", ZoneType.Library);
        var spell = game.Place(game.Alice, "Transforming Flourish", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        var context = game.Context(game.Alice);

        Assert.Equal(worthwhile, CastJudge.WouldCast(context, spell));
        Assert.Equal(!worthwhile, EmptySpellRule.DoesNothing(context, game.Alice, spell, free: false));
    }

    private static bool HarmsTheFirstTarget(EffectDef effect) =>
        effect.DescribeBorrowedTarget() == 0
        || (effect is EffectDef.Instructions steps
            ? steps.Steps.Any(HarmsTheFirstTarget)
            : effect is not EffectDef.ExileThenReturn
                && effect.DescribeRecipientChange() is { Helps: false, Who: Affected.Target { Slot: 0 } });

    [Theory]
    [InlineData("Lich's Caress")]
    [InlineData("Gild")]
    [InlineData("Infernal Grasp")]
    [InlineData("Pharika's Cure")]
    [InlineData("Reckless Spite")]
    [InlineData("Time Wipe")]
    public void ItIsOfferedOnceAnOpponentHasSomethingToLose(string name)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Craw Wurm");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "WWWUUUBBBBB");
        game.SetTurn(game.Alice);
        bool Offered() => LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, spell));

        Assert.False(Offered());
        // Two: Reckless Spite must have two targets, and one for one is no gain.
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Hill Giant");
        Assert.True(Offered());
    }

    // CR 608.2d: with nothing to destroy, only the bot's own creature would come back.
    [Fact]
    public void TimeWipe_OnAnEmptyTable_IsHeld()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Time Wipe", ZoneType.Hand);

        Assert.True(EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false));
    }

    // A pump or a counter helps what it names: with only the other side's creatures to name, the card or token beside it
    // does not pay for the help (CR 608.2c).
    [Fact]
    public void EveryDefinedHelpWithARider_WithOnlyTheOtherSidesToHelp_IsHeld()
    {
        var spells = DefinedSteps().Where(d => Targeted(d.Spell).Any(change =>
            change is { Helps: true, Who: Affected.Target target }
            // The untap and grants help the caster once this slot's creature is under their control (CR 608.2c).
            && d.Spell.DescribeBorrowedTarget() != target.Slot)
            && !OptionalHelpWithIndependentPayoff(d.Name)).Select(d => d.Name).ToList();

        using var game = WithLibraries();
        foreach (var theirs in new[] { "Wind Drake", "Craw Wurm" }) game.Place(game.Bob, theirs);
        var context = game.Context(game.Alice);
        var offered = spells.Where(name => !EmptySpellRule.DoesNothing(context, game.Alice,
            game.Place(game.Alice, name, ZoneType.Hand), free: false)).Order(StringComparer.Ordinal).ToList();

        Assert.True(spells.Count >= 25, $"only {spells.Count} such definitions found");
        offered.RemoveAll(name => NoneOrNoneNeeded(game, name, out _));
        Assert.True(offered.Count == 0, "Offered with only the other side's to help: " + string.Join(", ", offered));
    }

    private static bool OptionalHelpWithIndependentPayoff(string name) =>
        NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Spell is
        {
            Targets: [{ Min: > 0 }, { Min: 0 }],
            Effect: EffectDef.Instructions
            {
                Steps: [EffectDef.PlayersDraw, EffectDef.PutCounters]
                    or [EffectDef.Destroy, EffectDef.ReturnFromGraveyard],
            },
        };

    // CR 115.6: an optional benefit can be left empty while the required instruction pays for the spell.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOptionalCounterOrReturnDoesNotForceTheBotToHelpAnOpponent(bool worthwhile)
    {
        var spells = DefinedSteps().Where(d => OptionalHelpWithIndependentPayoff(d.Name)).ToArray();
        Assert.NotEmpty(spells);

        foreach (var (name, steps) in spells)
        {
            var books = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 20)]);
            using var game = new TestGame(worthwhile ? books : new TestSeat(Deck: []), books);
            game.SetTurn(game.Alice);
            var enemy = worthwhile ? game.Place(game.Bob, "Craw Wurm") : null;
            if (!worthwhile && steps.Steps[0] is EffectDef.Destroy)
                game.Place(game.Alice, "Craw Wurm");
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, "BBBBUUUUCCC");
            var context = game.Context(game.Alice);
            var engineOffers = LegalActionEnumerator.ForPriority(context, game.Alice)
                .OfType<PriorityAction.CastSpell>().Any(cast => cast.Card == spell);
            Assert.True(engineOffers == worthwhile, $"{name}: engine offered={engineOffers}, expected={worthwhile}");
            var clientHolds = EmptySpellRule.DoesNothing(context, game.Alice, spell, free: false);
            Assert.True(clientHolds != worthwhile, $"{name}: client held={clientHolds}, worthwhile={worthwhile}");

            var definition = context.SpellDefinitions!(spell, game.Alice)!;
            var optional = definition.TargetRequests[1];
            var pool = TargetEvaluator.Pool(optional.Spec, context, new TargetChooser(game.Alice, spell, SourceIsSpell: true));
            if (enemy is not null) Assert.DoesNotContain(enemy, pool);
            var prompt = optional.WithCandidates(pool) with { Effect = definition.Effect, RequirementIndex = 1, RequirementCount = 2 };
            var engine = new HeuristicBotAgent();
            var desktop = new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 17));
            Assert.Empty(await engine.ChooseTargetsAsync(context, prompt));
            Assert.Empty(await desktop.ChooseTargetsAsync(context, prompt));
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task RevealingAHandWithAnOptionalBenefit_UsesHandSizeAndFriendlyTargets(
        bool opposingHand, bool friendlyTarget, bool worthwhile)
    {
        var spells = BotDefinitionCards.InDefinedNamespace()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Targets: [_, { Min: 0 }], Effect: EffectDef.Instructions steps }
                && steps.Steps is [EffectDef.ChooseFromRevealedHand, EffectDef.PutCounters { Who: Affected.Target { Slot: 1 } } counter]
                && counter.DescribeRecipientChange() is { Helps: true })
            .Select(d => d.Name).ToArray();
        Assert.NotEmpty(spells);

        using var game = WithLibraries();
        var enemy = game.Place(game.Bob, "Wind Drake");
        if (opposingHand) game.Place(game.Bob, "Forest", ZoneType.Hand);
        var friend = friendlyTarget ? game.Place(game.Alice, "Hill Giant") : null;
        var engine = new HeuristicBotAgent();
        var desktop = new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 17));
        foreach (var name in spells)
        {
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            var context = game.Context(game.Alice);
            Assert.Equal(worthwhile, CastJudge.WouldCast(context, spell));
            Assert.Equal(!worthwhile, EmptySpellRule.DoesNothing(context, game.Alice, spell, free: false));
            var definition = context.SpellDefinitions!(spell, game.Alice)!;
            var optional = definition.TargetRequests[1].WithCandidates(friend is null ? [enemy] : [enemy, friend]) with
            {
                Effect = definition.Effect,
                RequirementIndex = 1,
                RequirementCount = 2,
            };
            object[] expected = friend is null ? [] : [friend];
            Assert.Equal(expected, (await engine.ChooseTargetsAsync(context, optional)).ToArray());
            Assert.Equal(expected, (await desktop.ChooseTargetsAsync(context, optional)).ToArray());
        }
    }

    [Theory]
    [InlineData("Titan's Strength")]
    [InlineData("Moment of Triumph")]
    [InlineData("Kindled Heroism")]
    public void APumpIsOfferedOnceTheBotHasACreature(string name)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Craw Wurm");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "WWWUUUBBBRRRGG");
        game.SetTurn(game.Alice);
        bool Offered() => LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, spell));

        Assert.False(Offered());
        game.Place(game.Alice, "Hill Giant");
        Assert.True(Offered());
    }

    // No legal target, so it can't be cast (CR 601.2c), or "up to one", cast with none for what is beside it (CR 115.6).
    private static bool NoneOrNoneNeeded(TestGame game, string name, out IReadOnlyList<object> pool)
    {
        var context = game.Context(game.Alice);
        var card = game.Alice.Zones.Hand.GetCards().First(held => held.Name == name);
        var request = context.SpellDefinitions!(card, game.Alice)!.TargetRequests[0];
        pool = TargetEvaluator.Pool(request.Spec, context, new TargetChooser(game.Alice, card, SourceIsSpell: true));
        return pool.Count == 0 || request.MinTargets == 0;
    }

    // With an empty library the bot holds every spell that draws, whatever it targets (CR 704.5b).
    private static TestGame WithLibraries()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 20)]);
        return new TestGame(seat, seat);
    }

    private static IEnumerable<(string Name, EffectDef.Instructions Spell)> DefinedSteps() =>
        BotDefinitionCards.InDefinedNamespace()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: EffectDef.Instructions })
            .Select(d => (d.Name, (EffectDef.Instructions)d.Faces[0].Spell!.Effect));

    private static IEnumerable<EffectDef.RecipientChange> Targeted(EffectDef effect) => effect is EffectDef.Sequence sequence
        ? sequence.Steps.SelectMany(Targeted)
        : effect.DescribeRecipientChange() is { Who: Affected.Target } change ? [change] : [];

    private static bool TakesAPermanent(EffectDef step) => step is EffectDef.Destroy { Who: Affected.Target }
        or EffectDef.Exile or EffectDef.DealDamage { Recipient: Affected.Target };
}
