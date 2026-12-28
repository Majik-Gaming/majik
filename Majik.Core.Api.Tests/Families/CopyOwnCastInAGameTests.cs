using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class CopyOwnCastInAGameTests
{
    private const string Line = "When you cast this spell, copy it.";
    private const string Fixture = "Fixture Copying Relic";

    [Theory]
    [InlineData(2, "Counterspell", "UU", ZoneType.Graveyard)]
    [InlineData(4, "Counterspell", "UU", ZoneType.Graveyard)]
    [InlineData(2, "Reprieve", "1W", ZoneType.Hand)]
    [InlineData(4, "Reprieve", "1W", ZoneType.Hand)]
    [InlineData(2, "Dissipate", "1UU", ZoneType.Exile)]
    [InlineData(4, "Dissipate", "1UU", ZoneType.Exile)]
    public async Task ARemovedPermanentSpellStillMakesItsCopy(int seats, string answer, string mana, ZoneType destination)
    {
        using var game = NewGame(seats);
        var original = Give(game, CardDefinition.Artifact(Fixture, "{1}"));
        var copies = game.Record<SpellCopiedEvent>();
        var cast = await SelfCastEventGame.Cast(game, game.Alice, original);
        await ScenarioKit.Cast(game, game.Players[^1], answer, mana, cast);
        await game.ResolveAsync();

        Assert.Equal(destination, original.Zone);
        Assert.Same(game.Alice, Assert.Single(copies).Spell.Controller);
        Assert.Single(Tokens(game.Alice, original.Name));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CounteringOnlyTheCopyLetsTheOriginalResolve(int seats)
    {
        using var game = NewGame(seats);
        var original = Give(game, CardDefinition.Artifact(Fixture, "{1}"));
        var cast = await SelfCastEventGame.Cast(game, game.Alice, original);
        await AnnounceThenResolveTrigger(game);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);
        Assert.Same(cast, game.Services.Stack.GetAll().OfType<Spell>().Single(spell => !spell.IsCopy));
        await ScenarioKit.Cast(game, game.Players[^1], "Counterspell", "UU", copy);
        await game.ResolveAsync();

        Assert.Same(original, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
        Assert.Empty(Tokens(game.Alice, original.Name));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheTriggerCanBeCopiedUnderEitherController(int seats, bool otherController)
    {
        using var game = NewGame(seats);
        var original = Give(game, CardDefinition.Artifact(Fixture, "{1}"), owner: game.Bob, zone: ZoneType.Exile);
        var casts = game.Record<SpellCastEvent>();
        var copies = game.Record<SpellCopiedEvent>();
        await SelfCastEventGame.Cast(game, game.Alice, original);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>(),
            target => target.Object is TriggeredAbility);
        var copier = otherController ? game.Players[^1] : game.Alice;
        using (game.Game.EnterScope())
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, entry, copier, game.Services.EventBus));

        await game.ResolveAsync();
        Assert.Equal(new[] { copier, game.Alice }, copies.Select(copy => copy.Spell.Controller));
        Assert.Single(casts);
        Assert.Equal(1, game.Alice.SpellsCastThisTurn);
        Assert.Same(game.Bob, original.Owner);
        Assert.Same(game.Alice, original.Controller);
        Assert.Equal(otherController ? 1 : 2, Tokens(game.Alice, original.Name).Length);
        if (otherController)
            Assert.Same(copier, Assert.Single(Tokens(copier, original.Name)).Owner);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyEntersWithoutBeingCreatedOrCast(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Soul Warden");
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var original = Give(game, CardDefinition.Creature(Fixture, "{1}", 2, 3));
        var casts = game.Record<SpellCastEvent>();
        var copies = game.Record<SpellCopiedEvent>();
        var cast = await SelfCastEventGame.Cast(game, game.Alice, original);
        await AnnounceThenResolveTrigger(game);

        Assert.Empty(Tokens(game.Alice, original.Name));
        var copy = Assert.Single(copies).Spell;
        Assert.True(Assert.IsType<Spell>(copy).IsCopy);
        Assert.Same(cast, Assert.Single(casts).Spell);
        await game.ResolveAsync();

        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Single(Tokens(game.Alice, original.Name));
        Assert.Single(casts);
        Assert.Single(copies);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAnAuraKeepsTheCurrentTargetWithoutAPrompt(int seats)
    {
        using var game = NewGame(seats);
        var bearer = game.Place(game.Alice, "Grizzly Bears");
        var other = game.Place(game.Bob, "Hill Giant");
        var aura = Give(game, CardDefinition.Enchantment("Rancor", "{G}").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef()));
        var casts = game.Record<SpellCastEvent>();
        var original = await SelfCastEventGame.Cast(game, game.Alice, aura, bearer);
        await ScenarioKit.Cast(game, game.Bob, "Shunt", "1RR", original);
        game.Script(game.Bob).QueueTargets([other]);
        await ResolveTop(game);
        await ResolveTop(game);

        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);
        Assert.Same(other, Assert.Single(copy.ChosenTargets));
        Assert.DoesNotContain(game.Script(game.Alice).TargetRequestsSeen, request => request.CopyRetarget is not null);
        await game.ResolveAsync();

        Assert.Same(other, Assert.Single(Tokens(game.Alice, aura.Name)).AttachedTo);
        Assert.Same(other, Assert.IsAssignableFrom<Permanent>(aura).AttachedTo);
        Assert.Equal(2, casts.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyRetainsXAndKickerAfterTheSpellLeaves(int seats)
    {
        using var game = NewGame(seats);
        var card = Give(game, CardDefinition.Creature(Fixture, "{X}{R}", 2, 3).WithAbility(new KickerDef("{R}")));
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        game.AddMana(game.Alice, "3RR");
        game.Script(game.Alice).QueueX(3);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        var copies = game.Record<SpellCopiedEvent>();
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Equal(3, copy.ChosenX);
        Assert.True(copy.WasKicked);
        Assert.True(Assert.Single(Tokens(game.Alice, card.Name)).WasKicked);
    }

    [Fact]
    public async Task AControllerWhoLeavesWithTheTriggerWaitingGetsNoCopy()
    {
        using var game = NewGame(4);
        var source = Give(game, CardDefinition.Artifact(Fixture, "{1}"));
        var copies = game.Record<SpellCopiedEvent>();
        await SelfCastEventGame.Cast(game, game.Alice, source);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.Empty(copies);
        Assert.Equal(0, game.Services.Stack.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotCastsTheSpellAndLeavesNoChoiceAtTheCopy(bool desktopBot)
    {
        using var game = NewGame(2);
        game.SetTurn(game.Alice);
        var source = Give(game, CardDefinition.Creature(Fixture, "{0}", 2, 3));
        IPlayerAgent bot = desktopBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Single(Tokens(game.Alice, source.Name));
    }

    [Fact]
    public async Task TheWatchedProductPairsThisCastWithItsOwnCopyInstruction()
    {
        var product = new TriggerProductInAGameTests();
        product.ThePairIsInTheProductAndClaimed("self-cast", SelfCastTriggerFamily.Head, "copy-cast", CopyCastRow.OwnCast);
        await product.EachEventMakesTheInstructionHappenOnce("self-cast", SelfCastTriggerFamily.Head, "copy-cast", CopyCastRow.OwnCast);
        await product.TheControllerOfAStolenSourceGetsTheInstruction("self-cast", SelfCastTriggerFamily.Head, "copy-cast", CopyCastRow.OwnCast);
    }

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        return new(seat, seat, extra, dave: extra);
    }

    private static Card Give(TestGame game, CardDefinitionBuilder fixture, Player? owner = null, ZoneType zone = ZoneType.Hand)
    {
        owner ??= game.Alice;
        return game.Place(owner, (Card)DefinitionBuild.Build(fixture.WithAbility(ReadLine()).Build(), owner), zone);
    }

    private static TriggeredAbilityDef ReadLine() =>
        Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(Line,
            TriggeredLineFamily.Host(Fixture), out _));

    private static Permanent[] Tokens(Player player, string name) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == name)];

    private static async Task AnnounceThenResolveTrigger(TestGame game)
    {
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        await ResolveTop(game);
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }
}
