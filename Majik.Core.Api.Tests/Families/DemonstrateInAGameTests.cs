using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(DemonstrateKeywordFamily.FamilyName)]
public sealed partial class DemonstrateInAGameTests
{
    internal const string Technique = "Replication Technique";

    private static readonly DemonstrateKeywordFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayBothCopies(name, 2, doubleTokens: false));

    internal static bool ReadsDemonstrate(CardEntity card, PrintedLine line) => Family.Read(card, line) is not null;

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Technique)]
    [InlineData("Transforming Flourish")]
    public void StandalonePrintedDemonstrateHasOneReader(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(row), line => line.Number == 1);
        var reading = Assert.Single(FamilyRegistry.LineFamilies.Select(family => family.Read(row, line))
            .OfType<LineReading>());
        Assert.Equal(Family.Name, reading.Family);
        Assert.Equal(Demonstrate.Keyword, Family.TryRender(reading));
        Assert.Equal(new AbilityDef.Keyword(Demonstrate.Keyword), Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), row));
        Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(row, line) is not null);
        foreach (var mutant in new[]
        {
            reading with { Parameters = "2" }, reading with { Rest = " and draw a card" },
        })
        {
            Assert.Null(Family.TryRender(mutant));
            Assert.Null(Family.Define(mutant));
        }
    }

    [Theory]
    [InlineData("Demonstrate 2")]
    [InlineData("Demonstrate, flying")]
    [InlineData("Demonstrate, then draw a card.")]
    [InlineData("That spell gains demonstrate.")]
    public void RejectsOtherWording(string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", Layout = "normal", OracleText = text };
        Assert.Null(Family.Read(row, text));
    }

    [Fact]
    public void ThePoolPrintsSixStandaloneDemonstrateLines() =>
        Assert.Equal(6, FamilyCards.PoolLines().Sum(pair => pair.Lines.Count(line => ReadsDemonstrate(pair.Card, line))));

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Technique, Demonstrate.Keyword)]
    public Task EachCopyControllerChoosesTheirOwnTargetAndTheOpponentsCopyResolvesFirst(int seats) =>
        PlayBothCopies(Technique, seats, doubleTokens: true);

    internal static async Task PlayBothCopies(string name, int seats, bool doubleTokens = false)
    {
        if (name == DestroyThenExileUntilInAGameTests.Flourish)
        {
            await DestroyThenExileUntilInAGameTests.PlayDemonstrate(seats);
            return;
        }

        if (name == TargetControllerSpellGame.Demonstrated)
        {
            await TargetControllerSpellGame.PlaysDemonstrate(seats);
            return;
        }

        using var floor = seats > 2 ? TestGame.AtLeastSeats(seats) : null;
        using var game = new TestGame(playersGame: true);
        var (alice, bob) = (game.Alice, game.Bob);
        var opponent = game.Players.Count == 2 ? bob : game.Carol;
        game.SetTurn(alice);
        if (doubleTokens) await ScenarioKit.PutReplacement(game, alice, "Doubling Season");
        var originalTarget = game.Place(alice, "Grizzly Bears");
        var aliceTarget = game.Place(alice, "Hill Giant");
        var opponentTarget = game.Place(opponent, "Ornithopter");
        var copied = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();

        var card = await ScenarioKit.Cast(game, alice, name, "4U", originalTarget);
        Assert.Contains(card.Abilities.OfType<KeywordAbility>(), marker => marker.Keyword == Demonstrate.Keyword);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([aliceTarget]);
        game.Script(alice).QueueChoice(options =>
        {
            Assert.Equal(game.Players.Count - 1, options.Count);
            Assert.Contains(opponent, options);
            return [opponent];
        });
        game.Script(opponent).QueueTargets([opponentTarget]);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Same(original, Assert.Single(casts).Spell);
        Assert.Equal(1, game.Services.TurnState.SpellsCastThisTurnByAnyone);
        Assert.Collection(copied, copy =>
        {
            Assert.Same(original, copy.Original);
            Assert.Same(alice, copy.Spell.Controller);
            Assert.Same(aliceTarget, Assert.Single(((Spell)copy.Spell).ChosenTargets));
        }, copy =>
        {
            Assert.Same(original, copy.Original);
            Assert.Same(opponent, copy.Spell.Controller);
            Assert.Same(opponentTarget, Assert.Single(((Spell)copy.Spell).ChosenTargets));
        });
        Assert.Equal([copied[1].Spell, copied[0].Spell, original],
            resolved.Select(item => item.StackObject).OfType<Spell>());
        var expected = doubleTokens ? new[] { "Grizzly Bears", "Grizzly Bears", "Hill Giant", "Hill Giant" }
            : ["Grizzly Bears", "Hill Giant"];
        Assert.Equal(expected, Tokens(alice).Order(StringComparer.Ordinal));
        Assert.Equal(["Ornithopter"], Tokens(opponent));
    }

    [Theory]
    [InlineData("original")]
    [InlineData("trigger")]
    [InlineData("decline")]
    public async Task TheCopyOfferDependsOnTheTriggerAndSurvivesACounteredOriginal(string outcome)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var first = game.Place(alice, "Grizzly Bears");
        var second = game.Place(alice, "Hill Giant");
        var opponentTarget = game.Place(bob, "Ornithopter");
        await game.EnterAsync(bob, "Leyline of Sanctity");
        await game.ResolveAsync();
        Assert.True(Majik.Core.Rules.PlayerStaticAbilities.HasHexproof(bob));
        await ScenarioKit.Cast(game, alice, Technique, "4U", first);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        var trigger = PutDemonstrateOnStack(game);
        if (outcome == "trigger")
            await ScenarioKit.Cast(game, bob, "Tale's End", "1U", trigger);
        if (outcome == "original")
            await ScenarioKit.Cast(game, bob, "Counterspell", "UU", original);
        var copies = game.Record<SpellCopiedEvent>();
        var choices = new List<Decision>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision.Context.Prompt.StartsWith(Demonstrate.Keyword, StringComparison.Ordinal))
                choices.Add(entry.Decision);
        };
        game.Script(alice).QueueYesNo(outcome != "decline");
        if (outcome == "original")
        {
            game.Script(alice).QueueTargets([second]);
            game.Script(alice).QueueChoice(pool =>
            {
                Assert.Contains(bob, pool);
                return [bob];
            });
            game.Script(bob).QueueTargets([opponentTarget]);
        }
        await game.ResolveAsync();

        if (outcome == "original")
        {
            Assert.Collection(choices, decision => Assert.IsType<YesNo>(decision),
                decision => Assert.IsType<ChooseOne<Player>>(decision));
            Assert.Equal(2, copies.Count);
            Assert.All(copies, copy => Assert.Same(original, copy.Original));
            Assert.Equal(["Hill Giant"], Tokens(alice));
            Assert.Equal(["Ornithopter"], Tokens(bob));
        }
        else
        {
            if (outcome == "decline") Assert.IsType<YesNo>(Assert.Single(choices));
            else Assert.Empty(choices);
            Assert.Empty(copies);
            Assert.Equal(["Grizzly Bears"], Tokens(alice));
            Assert.Empty(Tokens(bob));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOpponentMayKeepTheIllegalInheritedTargetWithOrWithoutALegalNewTarget(bool hasAlternative)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var target = game.Place(alice, "Grizzly Bears");
        var ownCopyTarget = game.Place(alice, "Hill Giant");
        if (hasAlternative) game.Place(bob, "Ornithopter");
        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, alice, Technique, "4U", target);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([ownCopyTarget]);
        if (hasAlternative) game.Script(bob).QueueTargets([]);
        await game.ResolveAsync();

        Assert.Equal(2, copies.Count);
        Assert.Same(ownCopyTarget, Assert.Single(((Spell)copies[0].Spell).ChosenTargets));
        Assert.Same(bob, copies[1].Spell.Controller);
        Assert.Same(target, Assert.Single(((Spell)copies[1].Spell).ChosenTargets));
        Assert.Equal(hasAlternative ? 1 : 0, game.Script(bob).TargetRequestsSeen.Count);
        Assert.Equal(["Grizzly Bears", "Hill Giant"], Tokens(alice).Order(StringComparer.Ordinal));
        Assert.Empty(Tokens(bob));
    }

    [Fact]
    public async Task ACopyOfTheTriggerChoosesForItsNewController()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        game.SetTurn(alice);
        var first = game.Place(alice, "Grizzly Bears");
        var second = game.Place(bob, "Hill Giant");
        var third = game.Place(carol, "Ornithopter");
        await ScenarioKit.Cast(game, alice, Technique, "4U", first);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        var trigger = PutDemonstrateOnStack(game);
        using (game.Game.EnterScope())
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(), entry => ReferenceEquals(entry.Object, trigger));
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, bob, game.Services.EventBus);
        }
        game.Script(bob).QueueYesNo(true);
        game.Script(bob).QueueTargets([second]);
        game.Script(bob).QueueChoice(_ => [carol]);
        game.Script(carol).QueueTargets([third]);
        game.Script(alice).QueueYesNo(false);
        var copies = game.Record<SpellCopiedEvent>();
        await game.ResolveAsync();

        Assert.Equal(new[] { bob, carol }, copies.Select(copy => copy.Spell.Controller));
        Assert.All(copies, copy => Assert.Same(original, copy.Original));
        Assert.Equal(["Grizzly Bears"], Tokens(alice));
        Assert.Equal(["Hill Giant"], Tokens(bob));
        Assert.Equal(["Ornithopter"], Tokens(carol));
    }

    private static TriggeredAbility PutDemonstrateOnStack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        return Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(),
            trigger => trigger.KeywordName == Demonstrate.Keyword);
    }

    private static IEnumerable<string> Tokens(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken).Select(card => card.Name);
}
