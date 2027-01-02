using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("Compares each spell's result and price with and without an announced sacrifice.")]
public sealed class LinkedCastInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates("High Fae Negotiator", 1)]
    [Validates("High Fae Negotiator", 2)]
    [Validates("High Fae Negotiator", 3)]
    public Task NegotiatorCopyRetainsTheAnnouncedBargain(int seats, bool bargain) => PlayNegotiator(seats, bargain);

    private static async Task PlayNegotiator(int seats, bool bargain, bool playersGame = false)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: playersGame);
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "High Fae Negotiator", ZoneType.Hand);
        var material = game.Place(you, "Ornithopter");
        game.AddMana(you, "3BB");
        var life = game.Players.Select(player => player.LifeTotal).ToArray();
        var casts = game.Record<SpellCastEvent>();

        var context = game.Context();
        var dryRun = new OfferDryRun(context, game.Services.Effects);
        var offers = CastOptions.Candidates(you, context, only: card).Select(dryRun.Offer).OfType<CastOption>();
        var way = Assert.Single(offers, option => option.Id == (bargain ? "normal-bargain" : CastOptions.NormalId));
        Assert.True(await game.ActAsync(you, OptionalCastPriceInAGameTests.Action(way)));
        using (game.Game.EnterScope())
        {
            var spell = Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top);
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, you);
            Fx.Counter(game.Services.Stack, spell);
        }
        var fork = PutCountersCostInAGameTests.Fork(game.Game);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(life[0] + (bargain ? 3 : 0), fork.Game.Players[0].LifeTotal);
        await game.ResolveAsync();

        var token = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Cards.Permanent>(),
            permanent => permanent.IsToken && permanent.Name == card.Name);
        Assert.True(token.HasEffectiveKeyword("Flying"));
        Assert.Equal(bargain, token.WasBargained);
        Assert.Same(card, Assert.Single(casts).Spell.Card);
        Assert.Equal(bargain ? ZoneType.Graveyard : ZoneType.Battlefield, material.Zone);
        Assert.Equal(life[0] + (bargain ? 3 : 0), you.LifeTotal);
        for (var index = 1; index < seats; index++)
            Assert.Equal(life[index] - (bargain ? 3 : 0), game.Players[index].LifeTotal);
        if (!bargain) return;
        var battlefieldCopy = Assert.Single(TokenFactory.CreateCopies(token, game.Bob, zones: game.Services.Zones));
        await game.ResolveAsync();
        Assert.False(battlefieldCopy.WasBargained);
        Assert.Equal(life[1] - 3, game.Bob.LifeTotal);
        game.Leave(token, ZoneType.Exile);
        game.Enter(you, card);
        await game.ResolveAsync();
        Assert.False(card.WasBargained);
        Assert.Equal(life[0] + 3, you.LifeTotal);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Archon's Glory")]
    [InlineData("Candy Grapple")]
    [InlineData("Diminisher Witch")]
    [InlineData("Hamlet Glutton")]
    [InlineData("Ice Out")]
    [InlineData("Johann's Stopgap")]
    [InlineData("Kellan's Lightblades")]
    [InlineData("Stonesplitter Bolt")]
    [InlineData("Tenacious Tomeseeker")]
    [InlineData("Troublemaker Ouphe")]
    [Validates("Archon's Glory", 1)]
    [Validates("Archon's Glory", 2)]
    [Validates("Candy Grapple", 1)]
    [Validates("Candy Grapple", 2)]
    [Validates("Diminisher Witch", 1)]
    [Validates("Diminisher Witch", 2)]
    [Validates("Hamlet Glutton", 1)]
    [Validates("Hamlet Glutton", 2)]
    [Validates("Hamlet Glutton", 3)]
    [Validates("Hamlet Glutton", 4)]
    [Validates("Ice Out", 1)]
    [Validates("Ice Out", 2)]
    [Validates("Ice Out", 3)]
    [Validates("Johann's Stopgap", 1)]
    [Validates("Johann's Stopgap", 2)]
    [Validates("Johann's Stopgap", 3)]
    [Validates("Stonesplitter Bolt", 1)]
    [Validates("Stonesplitter Bolt", 2)]
    [Validates("Kellan's Lightblades", 1)]
    [Validates("Kellan's Lightblades", 2)]
    [Validates("Tenacious Tomeseeker", 1)]
    [Validates("Tenacious Tomeseeker", 2)]
    [Validates("Troublemaker Ouphe", 1)]
    [Validates("Troublemaker Ouphe", 2)]
    public async Task AnnouncedSacrificeChangesOnlyItsPrintedReward(string card)
    {
        foreach (var seats in new[] { 2, 4 }) await PlayBargain(card, seats);
    }

    internal static async Task PlayBargain(string card, int seats, bool playersGame = false)
    {
        if (card == "High Fae Negotiator")
        {
            foreach (var paid in new[] { false, true })
                await PlayNegotiator(seats, paid, playersGame);
            return;
        }

        foreach (var bargain in new[] { false, true })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(playersGame: playersGame);
            Table.Count();
            var you = game.Alice;
            var foe = game.Players[^1];
            game.SetTurn(you);
            var spell = game.Place(you, card, ZoneType.Hand);
            var (mana, target, check) = Prepare(game, you, foe, card, bargain);
            await CastWithMaterial(game, you, spell, mana, target, bargain, seats == 2 ? "Ornithopter" : "Fervor");
            await game.ResolveAsync();
            check();
        }
    }

    [Fact]
    public async Task AZeroBoltStillPaysBargainAndDoesNoDamage()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        var spell = game.Place(you, "Stonesplitter Bolt", ZoneType.Hand);
        game.Script(you).QueueX(0);
        var damage = game.Record<DamageDealtEvent>();
        await CastWithMaterial(game, you, spell, "R", target, paid: true);
        await game.ResolveAsync();
        Assert.Empty(damage);
        Assert.Equal(0, target.MarkedDamage);
    }

    internal static bool ReadsBargainEntry(TriggeredAbilityDef? frame) =>
        frame is { When: TriggerDef.EntersSelf, If: ConditionDef.SourceWasKicked { LinkedPrice: OptionalPriceKind.Bargain } };

    internal static async Task PlayEntry(string card, Variant variant, int seats)
    {
        foreach (var paid in new[] { false, true })
        {
            using var game = Table.New(variant, atLeast: seats);
            await ResolveEntry(game, card, paid);
        }
    }

    internal static Task PlayEntryReading(TestGame game, string card, TriggeredAbilityDef? ability, bool sourceLeaves = false)
    {
        var fixture = WithBargain(CardDefinition.Creature(card, "{2}", 3, 5));
        if (ability is not null) fixture.WithAbility(ability);
        return ResolveEntry(game, card, paid: true, fixture.Build(), sourceLeaves);
    }

    private static async Task ResolveEntry(TestGame game, string card, bool paid, CardDefinition? fixture = null,
        bool sourceLeaves = false)
    {
        var table = Table.Of(game);
        var caster = table.Owner;
        var controller = table.Variant == Variant.Copy ? table.You : caster;
        game.SetTurn(caster);
        var entrant = (Permanent)(fixture is null ? game.Place(caster, card, ZoneType.Hand)
            : game.Place(caster, DefinitionBuild.Build(fixture, caster), ZoneType.Hand));
        await CastWithMaterial(game, caster, entrant, entrant.ManaCost, null, paid);
        var foe = game.Players.First(player => player != controller);
        var (_, target, check) = Prepare(game, controller, foe, card, paid);
        if (card == "Troublemaker Ouphe")
        {
            var artifact = game.Place(foe, "Memnite");
            game.Script(controller).OtherTargets = request =>
            {
                Assert.Contains(artifact, request.LegalCandidates);
                Assert.Contains(target, request.LegalCandidates);
                return [target!];
            };
        }
        else ChooseTarget(game, controller, target);
        using (game.Game.EnterScope())
        {
            var spell = Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top);
            if (table.Variant == Variant.Copy) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, controller);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
            if (table.Variant == Variant.Copy)
            {
                Fx.Counter(game.Services.Stack, spell);
                entrant = Assert.Single(controller.Zones.Battlefield.CardsView.OfType<Permanent>(),
                    piece => piece.IsToken && piece.Name == card);
            }
        }
        if (table.Variant == Variant.ControlChange) game.Services.Effects.Register(ControlEffects.Gain(entrant, table.You));
        if (sourceLeaves) ScenarioKit.Leave(game, entrant, ZoneType.Exile);
        await game.ResolveAsync();
        check();
    }

    private static CardDefinitionBuilder WithBargain(CardDefinitionBuilder builder) =>
        builder.WithAbility(new OptionalCastPriceFamily().Define(new LineReading(OptionalCastPriceFamily.FamilyName, "Bargain"))!.Value.Single());

    internal const string BargainSpellClause = "this spell was bargained,";

    internal static string BargainSpellCard(string words) =>
        words.StartsWith("target creature gets +2/+2", StringComparison.OrdinalIgnoreCase) ? "Archon's Glory"
        : words.StartsWith("target creature gets -3/-3", StringComparison.OrdinalIgnoreCase) ? "Candy Grapple"
        : words.Contains(" deals X damage to target creature or planeswalker", StringComparison.Ordinal)
            ? "Stonesplitter Bolt"
        : words.Contains("target attacking or blocking creature", StringComparison.Ordinal) ? "Kellan's Lightblades"
        : "Torch the Tower";

    internal static async Task PlayBargainSpell(string card, Variant variant, int seats, bool countered = false)
    {
        foreach (var paid in new[] { false, true })
        {
            using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
            if (card == "Torch the Tower")
            {
                var family = new InstructionSpellFamily();
                var reading = Assert.Single(family.LinesOf(card)).Reading;
                await PlayBargainSpellReading(game, card, family.DefineSpell(reading), paid, countered);
                continue;
            }
            await ResolveBargainSpell(game, card, paid, countered: countered);
        }
    }

    internal static Task PlayBargainSpellReading(TestGame game, string card, SpellDef? spell, bool paid = true,
        bool countered = false)
    {
        var fixture = WithBargain(CardDefinition.Instant(card, EmbeddedCardRepository.Shared.GetByName(card)!.ManaCost!));
        if (spell is not null) fixture.WithSpell(spell);
        return ResolveBargainSpell(game, card, paid, fixture.Build(), countered);
    }

    private static async Task ResolveBargainSpell(TestGame game, string card, bool paid, CardDefinition? fixture = null,
        bool countered = false)
    {
        var table = Table.Of(game);
        var you = table.Variant == Variant.Copy ? table.Owner : table.You;
        var foe = game.Players.First(player => player != you);
        game.SetTurn(you);
        var owner = table.Owner;
        var from = owner == you ? ZoneType.Hand : ZoneType.Exile;
        var spell = fixture is null ? game.Place(owner, card, from)
            : (Card)game.Place(owner, DefinitionBuild.Build(fixture, owner), from);
        if (from == ZoneType.Exile) ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
        var rewardController = card == "Torch the Tower" ? table.You : you;
        var (mana, target, check) = Prepare(game, rewardController, foe, card, paid);
        if (countered && !paid)
        {
            await CastWithMaterial(game, you, spell, mana, target, paid: true);
            using var scope = game.Game.EnterScope();
            Fx.Counter(game.Services.Stack, Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top));
            Assert.False(spell.WasBargained);
            game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
            if (card == "Stonesplitter Bolt") game.Script(you).QueueX(1);
        }
        await CastWithMaterial(game, you, spell, mana, target, paid);
        if (table.Variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            var original = Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top);
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, table.You);
            Fx.Counter(game.Services.Stack, original);
        }
        await game.ResolveAsync();
        check();
    }

    private static async Task CastWithMaterial(TestGame game, Player caster, Card spell, string mana, object? target,
        bool paid, string materialName = "Ornithopter")
    {
        game.AddMana(caster, mana);
        var context = game.Context(caster);
        var dryRun = new OfferDryRun(context, game.Services.Effects);
        var plain = spell.Zone == ZoneType.Exile ? CastOptions.FromExileId : CastOptions.NormalId;
        var material = game.Place(caster, materialName);
        if (paid) game.Script(caster).QueueChoice(choices => [Assert.Single(choices, choice => ReferenceEquals(choice, material))]);
        var id = paid ? plain + "-bargain" : plain;
        var choice = Assert.Single(CastOptions.Candidates(caster, context, only: spell), way => way.Id == id);
        if (target is not null) ChooseTarget(game, caster, target);
        Assert.True(await game.ActAsync(caster, OptionalCastPriceInAGameTests.Action(Assert.IsType<CastOption>(dryRun.Offer(choice)))));
        Assert.True(caster.ManaPool.IsEmpty);
        Assert.Equal(paid ? ZoneType.Graveyard : ZoneType.Battlefield, material.Zone);
    }

    private static void ChooseTarget(TestGame game, Player caster, object? target) =>
        game.Script(caster).OtherTargets = request => request.LegalCandidates.Contains(target)
            ? [target!] : request.LegalCandidates.Take(request.MinTargets).ToArray();

    [Theory]
    [InlineData(false, 309, false)]
    [InlineData(false, 727, true)]
    [InlineData(true, 309, false)]
    [InlineData(true, 727, true)]
    public async Task BothBotsSpendAnExpendableArtifactOnlyWhenTheRemovalNeedsIt(bool shipped, int seed, bool bargain)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            var seat = new TestSeat(Deck: ["Swamp", "Swamp", "Swamp", "Swamp", "Swamp"]);
            var extraSeat = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extraSeat, seed, dave: extraSeat, playersGame: true);
            var you = game.Alice;
            var card = game.Place(you, "Candy Grapple", ZoneType.Hand);
            var artifact = game.Place(you, "Ornithopter");
            var opponent = game.Place(game.Players[^1], bargain ? "Rumbling Baloth" : "Grizzly Bears");
            IPlayerAgent agent = shipped ? BotSeat.Create(you, "Default", seed, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, agent);
            game.SetTurn(you);
            game.AddMana(you, "1B");

            var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(card, cast.Card);
            Assert.True(await game.ActAsync(you, cast));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, opponent.Zone);
            Assert.Equal(bargain ? ZoneType.Graveyard : ZoneType.Battlefield, artifact.Zone);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsBargainForDoubledDamageWhenItFellsTheTarget(bool shipped, bool needsBargain)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            var seat = new TestSeat(Deck: ["Mountain", "Mountain", "Mountain", "Mountain"]);
            var extra = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extra, 762, dave: extra, playersGame: true);
            var you = game.Alice;
            var card = game.Place(you, "Stonesplitter Bolt", ZoneType.Hand);
            var material = game.Place(you, "Ornithopter");
            game.Place(you, "Grizzly Bears");
            var target = game.Place(game.Players[^1], needsBargain ? "Rumbling Baloth" : "Grizzly Bears");
            IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 762, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, bot);
            game.SetTurn(you);
            for (var i = 0; i < 3; i++) game.Place(you, "Mountain");

            var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(card, cast.Card);
            Assert.True(await game.ActAsync(you, cast));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, target.Zone);
            Assert.Equal(needsBargain ? ZoneType.Graveyard : ZoneType.Battlefield, material.Zone);
        }
    }

    [Fact]
    public async Task ThreeBargainCardsPlayInASeededFourBotGame()
    {
        const int seed = 118166;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        using var game = new TestGame(seat, seat, seat, seed, dave: seat, playersGame: true);
        var spells = new[] { "Candy Grapple", "Hamlet Glutton", "High Fae Negotiator" };
        var agents = new IPlayerAgent[game.Players.Count];
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            agents[index] = index % 2 == 0 ? BotSeat.Create(player, "Default", seed + index)
                : new HeuristicBotAgent();
            game.SetAgent(player, agents[index]);
            game.Place(player, "Ornithopter");
            game.Place(player, "Grizzly Bears");
        }

        using var diagnostics = EngineDiagnostics.Collect();
        var casts = game.Record<SpellCastEvent>();
        for (var index = 0; index < spells.Length; index++)
        {
            var player = game.Players[index];
            var name = spells[index];
            game.SetTurn(player, turn: index + 5);
            var card = game.Place(player, name, ZoneType.Hand);
            foreach (var land in new[] { "Swamp", "Swamp", "Forest", "Forest", "Forest" }) game.Place(player, land);
            game.AddMana(player, "BBGGCCCCC");
            var context = game.Context(player);
            var action = await agents[index].ChoosePriorityActionAsync(context);
            var offers = new OfferDryRun(context, game.Services.Effects);
            var reasons = CastOptions.Candidates(player, context, only: card).Select(way =>
            {
                offers.Offer(way, null, out var refusal);
                return $"{way.Id} ({refusal ?? "payable"})";
            });
            Assert.True(action is PriorityAction.CastSpell,
                $"{name} was passed by {agents[index].GetType().Name} with {string.Join(", ", reasons)}.");
            var cast = (PriorityAction.CastSpell)action;
            Assert.Same(card, cast.Card);
            Assert.True(await game.ActAsync(player, cast));
            await game.ResolveAsync();
            Assert.Contains(casts, record => ReferenceEquals(record.Spell.Card, card));
        }

        var end = await game.PlayOnAsync(game.Players[3], turn: 8, lastTurn: 100).WaitAsync(HangGuard.Bound);
        Assert.Equal(4, end.Standing.Rows.Count);
        Assert.Empty(diagnostics.Faults);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingBargainRestoresTheHandManaAndMaterial(bool atTargets)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Candy Grapple", ZoneType.Hand);
        var ordinaryCreature = game.Place(you, "Grizzly Bears");
        var foe = game.Place(game.Bob, "Rumbling Baloth");
        game.AddMana(you, "1B");
        Assert.DoesNotContain(Offers(game, card), way => way.Id == "normal-bargain");
        var artifact = (Permanent)game.Place(you, "Ornithopter");
        artifact.Tap();
        var enchantment = game.Place(you, "Fervor");
        var casts = game.Record<SpellCastEvent>();
        var script = game.Script(you);
        if (atTargets)
            script.QueueTargetChoice(_ => throw new CastCancelledException());
        else
        {
            script.QueueTargets([foe]);
            script.QueueChoice(candidates =>
            {
                Assert.Equal(2, candidates.Count);
                Assert.Contains(artifact, candidates);
                Assert.Contains(enchantment, candidates);
                throw new CastCancelledException();
            });
        }

        await Assert.ThrowsAsync<CastCancelledException>(() =>
            game.ActAsync(you, OptionalCastPriceInAGameTests.Action(OfferedWay(game, card, "normal-bargain"))));
        Assert.Empty(casts);
        Assert.Equal(ZoneType.Hand, card.Zone);
        Assert.False(card.WasBargained);
        Assert.True(artifact.IsPresentOnBattlefield);
        Assert.True(artifact.IsTapped);
        Assert.True(ordinaryCreature.IsPresentOnBattlefield);
        Assert.True(enchantment.IsPresentOnBattlefield);
        Assert.False(you.ManaPool.IsEmpty);
    }

    private static CastOption[] Offers(TestGame game, Card card)
    {
        var context = game.Context();
        var offered = new OfferDryRun(context, game.Services.Effects);
        return [.. CastOptions.Candidates(game.Alice, context, only: card).Select(offered.Offer).OfType<CastOption>()];
    }

    private static CastOption OfferedWay(TestGame game, Card card, string id)
    {
        var context = game.Context();
        var candidate = Assert.Single(CastOptions.Candidates(game.Alice, context, only: card), way => way.Id == id);
        var offered = new OfferDryRun(context, game.Services.Effects);
        var result = offered.Offer(candidate, null, out var why);
        Assert.True(result is not null, why);
        return result;
    }

    private static (string Mana, object? Target, Action Check) Prepare(TestGame game, Player you, Player foe,
        string card, bool paid)
    {
        switch (card)
        {
            case "Archon's Glory":
                var giant = (Permanent)game.Place(you, "Hill Giant");
                return ("W", giant, () =>
                {
                    Assert.Equal(5, giant.GetEffectivePower());
                    Assert.Equal(5, giant.GetEffectiveToughness());
                    Assert.Equal(paid, giant.HasEffectiveKeyword("Flying"));
                    Assert.Equal(paid, giant.HasEffectiveKeyword("Lifelink"));
                });
            case "Candy Grapple":
                var baloth = (Permanent)game.Place(foe, "Rumbling Baloth");
                return ("1B", baloth, () =>
                {
                    Assert.Equal(paid ? ZoneType.Graveyard : ZoneType.Battlefield, baloth.Zone);
                    if (!paid) Assert.Equal(1, baloth.GetEffectiveToughness());
                });
            case "Diminisher Witch":
                var bear = (Permanent)game.Place(foe, "Grizzly Bears");
                return ("2U", bear, () => Assert.Equal(paid ? 1 : 2, bear.GetEffectivePower()));
            case "Hamlet Glutton":
                var life = you.LifeTotal;
                return (paid ? "3GG" : "5GG", null, () =>
                {
                    var glutton = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.Name == card);
                    Assert.True(glutton.HasEffectiveKeyword("Trample"));
                    Assert.Equal(life + 3, you.LifeTotal);
                });
            case "High Fae Negotiator":
                var lifeTotals = game.Players.ToDictionary(player => player, player => player.LifeTotal);
                var damage = game.Record<DamageDealtEvent>();
                return ("3BB", null, () =>
                {
                    foreach (var (player, initialLife) in lifeTotals)
                        Assert.Equal(initialLife + (paid ? player == you ? 3 : -3 : 0), player.LifeTotal);
                    Assert.Empty(damage);
                });
            case "Ice Out":
                var opt = game.Place(foe, "Opt", ZoneType.Hand);
                game.PushSpell(foe, opt);
                var countered = game.Record<SpellCounteredEvent>();
                return (paid ? "UU" : "1UU", game.Services.Stack.Top,
                    () => Assert.Same(opt, Assert.Single(countered).CounteredSpell.Card));
            case "Johann's Stopgap":
                var permanent = game.Place(foe, "Fervor");
                var drawn = game.Place(you, "Island", ZoneType.Library);
                var targetZoneAtDraw = ZoneType.Battlefield;
                game.Services.EventBus.Subscribe<CardDrawnEvent>(e =>
                {
                    if (ReferenceEquals(e.Card, drawn)) targetZoneAtDraw = permanent.Zone;
                });
                return (paid ? "1U" : "3U", permanent, () =>
                {
                    Assert.Contains(drawn, you.Zones.Hand.GetCards());
                    Assert.Equal(ZoneType.Hand, targetZoneAtDraw);
                });
            case "Stonesplitter Bolt":
                var target = (Permanent)game.Place(foe, "Rumbling Baloth");
                const int x = 1;
                game.Script(you).QueueX(x);
                return ("1R", target, () => Assert.Equal(x * (paid ? 2 : 1), target.MarkedDamage));
            case "Kellan's Lightblades":
                var attacker = (Permanent)game.Place(foe, "Rumbling Baloth");
                game.SetTurn(foe, StepStateType.DeclareAttackers);
                LiveAttack.Declare(foe, you, attacker);
                return ("1W", attacker, () =>
                {
                    Assert.Equal(paid ? ZoneType.Graveyard : ZoneType.Battlefield, attacker.Zone);
                    if (!paid) Assert.Equal(3, attacker.MarkedDamage);
                });
            case "Tenacious Tomeseeker":
                var book = game.Place(you, "Opt", ZoneType.Graveyard);
                return ("2U", book, () => Assert.Equal(paid ? ZoneType.Hand : ZoneType.Graveyard, book.Zone));
            case "Torch the Tower":
                var creature = (Permanent)game.Place(foe, "Rumbling Baloth");
                var top = you.Zones.Library.CardsView[0];
                game.Script(you).QueueScryDecision(new([top], []));
                return ("R", creature, () =>
                {
                    Assert.Equal(paid ? 3 : 2, creature.MarkedDamage);
                    Assert.Equal(!paid, ReferenceEquals(top, you.Zones.Library.CardsView[0]));
                });
            case "Troublemaker Ouphe":
                var enchantment = game.Place(foe, "Fervor");
                return ("1G", enchantment, () => Assert.Equal(paid ? ZoneType.Exile : ZoneType.Battlefield, enchantment.Zone));
            default:
                throw new NotSupportedException(card);
        }
    }
}
