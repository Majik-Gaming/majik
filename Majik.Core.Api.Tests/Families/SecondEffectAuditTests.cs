using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal enum SecondEffect
{
    CopyOfManaOperand,
    NewSubtypeOfManaOperand,
    AlternatePriceUnderPlayPermission,
    CounterCancellationDuringDeath,
}

// A tag can refer to a single representative row of a broader theory.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class SecondEffectCaseAttribute(SecondEffect effect) : Attribute
{
    public SecondEffect Effect { get; } = effect;
}

[Trait("Category", "Guard")]
public sealed class SecondEffectAuditTests
{
    internal const string Plant = "Urza's Power Plant";
    internal const string Mine = "Urza's Mine";
    internal const string Tower = "Urza's Tower";
    internal const string Dragon = "Atsushi, the Blazing Sky";
    internal const string Fireblast = "Fireblast";

    // The reading is the condition on the other lands, the selected play instruction,
    // or undying's look back at its own object. Each row names the added effect and helper.
    private sealed record AuditCase(SecondEffect Effect, string Card, string Citation, string Helper,
        WholeLineFamily? Reader = null);

    private const string TronProof =
        "EldraziTronLandsInAGameTests.UrzasPowerPlant_MakesTwoWithBothOtherTronLands_OneOtherwise";

    private static readonly IReadOnlyList<AuditCase> Cases =
    [
        new(SecondEffect.CopyOfManaOperand, Plant, TronProof, "Vesuva"),
        new(SecondEffect.NewSubtypeOfManaOperand, Plant, TronProof, "Spreading Seas"),
        new(SecondEffect.AlternatePriceUnderPlayPermission, Dragon,
            "family:modal-triggered(dies;exile-two-through-next-turn;three-treasures)", Fireblast,
            new ModalTriggeredLineFamily()),
        new(SecondEffect.CounterCancellationDuringDeath, "Strangleroot Geist", "family:undying(this)",
            "Battlegrowth", new UndyingFamily()),
    ];

    [Fact]
    [SecondEffectCase(SecondEffect.CounterCancellationDuringDeath)]
    public Task UndyingReadsTheCountersBeforeTheyCancel() => Run(SecondEffect.CounterCancellationDuringDeath);

    [Fact]
    [SecondEffectCase(SecondEffect.AlternatePriceUnderPlayPermission)]
    public Task UnpricedPermissionOffersTheSacrificeCost() => Run(SecondEffect.AlternatePriceUnderPlayPermission);

    // Also used by the temporary historical theory, where the fixed test classes are absent.
    internal static Task Run(SecondEffect effect) => effect switch
    {
        SecondEffect.CopyOfManaOperand => PlayTron(effect, Plant, Mine, Tower, 2),
        SecondEffect.NewSubtypeOfManaOperand => PlayTron(effect, Plant, Mine, Tower, 1),
        SecondEffect.AlternatePriceUnderPlayPermission => PlayWithAlternatePrice(),
        SecondEffect.CounterCancellationDuringDeath => DieWithCounters(),
        _ => throw new ArgumentOutOfRangeException(nameof(effect)),
    };

    internal static async Task PlayTron(SecondEffect effect, string source, string operand, string other, int expected)
    {
        var audit = Case(effect);
        var representative = source == audit.Card;
        if (representative)
        {
            ReadCitedLine(audit);
            RequireAdmitted(source, operand, other, audit.Helper, "Island", "Sol Ring");
        }

        using var game = new TestGame();
        var land = game.Place(game.Alice, source);
        game.Place(game.Alice, other);

        if (effect == SecondEffect.CopyOfManaOperand)
        {
            // CR 605.1a, 613.1a, 707.2: the opponent's land supplies the copied
            // types, and only the copy is on the mana ability's controller's side.
            var model = (Permanent)game.Place(game.Bob, operand);
            if (representative)
            {
                // A second Plant leaves the measured one untapped and adds neither missing type.
                var control = game.Place(game.Alice, source);
                await ActivateMana(game, control);
                game.Alice.ManaPool.Colorless.Should().Be(1, "the opponent's Mine alone does not count");
                await SpendOnSolRing(game);
            }
            var copy = (Permanent)game.Place(game.Alice, audit.Helper, ZoneType.Hand);
            game.Script(game.Alice).QueueFromPile(model);
            game.Script(game.Alice).QueueYesNo(true);
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(copy))).Should().BeTrue();
            copy.GetEffectiveName().Should().Be(operand);
            copy.GetEffectiveSubtypes().Should().BeEquivalentTo(model.GetEffectiveSubtypes());
            copy.Controller.Should().BeSameAs(game.Alice);
            model.Controller.Should().BeSameAs(game.Bob);
        }
        else
        {
            // CR 305.7, 613.1d: setting a basic land type replaces the old land subtypes.
            var changed = (Permanent)game.Place(game.Alice, operand);
            changed.GetEffectiveSubtypes().Should().Contain(CardSubtype.Urzas);
            game.Place(game.Bob, "Island", ZoneType.Library);
            game.SetTurn(game.Bob);
            await CastAndResolve(game, game.Bob, audit.Helper, "1U", changed);
            changed.GetEffectiveSubtypes().Should().Equal(CardSubtype.Island);
            game.SetTurn(game.Alice);
        }

        await ActivateMana(game, land);
        game.Alice.ManaPool.Colorless.Should().Be(expected, $"{source} reads {operand} after {audit.Helper}");
        if (!representative) return;

        for (var i = 0; i < expected; i++)
            await SpendOnSolRing(game);
        game.Alice.ManaPool.Colorless.Should().Be(0, "each Sol Ring spent one of the mana produced by the land");
    }

    private static async Task ActivateMana(TestGame game, ICard land)
    {
        var mana = land.Abilities.OfType<IManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();
    }

    private static async Task SpendOnSolRing(TestGame game)
    {
        var ring = game.Place(game.Alice, "Sol Ring", ZoneType.Hand);
        (await game.CastAsync(game.Alice, ring)).Should().BeTrue();
        await game.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task PlayWithAlternatePrice()
    {
        var audit = Case(SecondEffect.AlternatePriceUnderPlayPermission);
        var trigger = Assert.IsType<TriggeredAbilityDef>(ReadCitedLine(audit).Single());
        Assert.IsType<TriggerDef.DiesSelf>(trigger.When);
        var modal = Assert.IsType<EffectDef.Modal>(trigger.Effect);
        var exileMode = Enumerable.Range(0, modal.Modes.Count)
            .Single(i => modal.Modes[i].Effect is EffectDef.ExileTopForPlay { Count: QuantityDef.Fixed { Value: 2 } });
        RequireAdmitted(audit.Card, audit.Helper, "Murder", "Mountain", "Swamp", "Wastes");

        await PlayFireblast(audit, exileMode, ZoneType.Hand, mountains: 2);
        await PlayFireblast(audit, exileMode, ZoneType.Exile, mountains: 1);
        await PlayFireblast(audit, exileMode, ZoneType.Exile, mountains: 2);
    }

    private static async Task PlayFireblast(AuditCase audit, int exileMode, ZoneType from, int mountains)
    {
        var fromExile = from == ZoneType.Exile;
        var table = LiveTable.Create(new Seat(
            Hand: fromExile ? ["Murder"] : [audit.Helper],
            Battlefield: [audit.Card, "Swamp", "Swamp", "Swamp", .. Enumerable.Repeat("Mountain", mountains)],
            Library: fromExile ? [audit.Helper, "Wastes"] : ["Wastes", "Wastes"], Wastes: 0), new Seat());
        using var facade = table.Facade;
        var dragon = table.In(table.Alice, ZoneType.Battlefield, audit.Card);
        var fireblast = table.In(table.Alice, fromExile ? ZoneType.Library : ZoneType.Hand, audit.Helper);
        var life = table.Bob.LifeTotal;
        CastOptionDto[]? offers = null;
        var expectedKind = fromExile ? "FromExile" : "Alternative";

        var cast = table.InMain(() =>
        {
            if (fromExile)
            {
                dragon.Zone.Should().Be(ZoneType.Graveyard);
                fireblast.Zone.Should().Be(ZoneType.Exile);
                table.Alice.Zones.Exile.GetCards().Select(c => c.Name).Should().BeEquivalentTo([audit.Helper, "Wastes"]);
            }

            table.PreferTargets.Clear();
            table.PreferTargets.Add(table.Bob.Id);
            offers = (table.Prompts.Last().LegalActions!.CastOptions ?? [])
                .Where(o => o.CardInstanceId == fireblast.InstanceId).ToArray();
            var offered = offers.SingleOrDefault(o => o.Kind == expectedKind && o.ManaCost == "{0}");
            return offered is null ? new PassPriorityCommand()
                : new CastSpellCommand(fireblast.InstanceId, [], null, null, offered.Id);
        });
        if (fromExile)
        {
            table.ModeAnswer = exileMode;
            table.PreferTargets.Add(dragon.InstanceId);
            var kill = table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Murder")));
            await table.RunAsync(prompt => kill(prompt) ?? cast(prompt));
        }
        else
        {
            await table.RunAsync(cast);
        }

        table.Problems.Should().BeEmpty();
        offers.Should().NotBeNull("the player received priority after the arrangement");
        var sacrificed = table.Alice.Zones.Graveyard.GetCards().Count(c => c.Name == "Mountain");
        if (mountains == 1)
        {
            offers.Should().BeEmpty("one Mountain cannot pay Fireblast's alternative cost (CR 118.9a, 601.2h)");
            fireblast.Zone.Should().Be(from);
            table.Bob.LifeTotal.Should().Be(life);
            sacrificed.Should().Be(0);
            return;
        }

        // CR 118.9a, 601.2b–h: the permission leaves the printed alternative available.
        var option = offers!.Should().ContainSingle($"{audit.Helper} can be offered from {from} for two Mountains").Subject;
        (option.Kind, option.Zone, option.ManaCost).Should().Be((expectedKind, from.ToString(), "{0}"));
        if (fromExile) option.Label.Should().Contain("from exile");
        sacrificed.Should().Be(2);
        fireblast.Zone.Should().Be(ZoneType.Graveyard);
        table.Bob.LifeTotal.Should().Be(life - 4);
    }

    private static async Task DieWithCounters()
    {
        var audit = Case(SecondEffect.CounterCancellationDuringDeath);
        var keyword = Assert.IsType<AbilityDef.Keyword>(ReadCitedLine(audit).Single()).Name;
        RequireAdmitted(audit.Card, audit.Helper, "Skinrender");

        await DieToSkinrender(audit, keyword, withCounter: false);
        await DieToSkinrender(audit, keyword, withCounter: true);
    }

    private static async Task DieToSkinrender(AuditCase audit, string keyword, bool withCounter)
    {
        using var game = new TestGame();
        var geist = (Permanent)game.Place(game.Alice, audit.Card);
        var original = geist.Ref;
        if (withCounter) await CastAndResolve(game, game.Alice, audit.Helper, "G", geist);
        var plus = withCounter ? 1 : 0;
        geist.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(plus);

        game.SetTurn(game.Bob);
        var moves = game.Record<CardMovedEvent>();
        (int Plus, int Minus, int Firings)? firstPriority = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, ObserveDeath);
        var skinrender = await CastAndResolve(game, game.Bob, "Skinrender", "2BB", geist);
        skinrender.Zone.Should().Be(ZoneType.Battlefield);

        // CR 603.10a, 702.93a, 704.5f/q, 704.8: the same check sees both the
        // lethal toughness and the opposite counters. Undying reads the old object.
        var returns = moves.Count(e => e.ArrivedCard == geist && e.FromZone == ZoneType.Graveyard && e.ToZone == ZoneType.Battlefield);
        var returnedCounters = geist.Counters.Count(CounterType.PlusOnePlusOne);
        var expectedReturns = withCounter ? 0 : 1;
        firstPriority.Should().NotBeNull("the game gave priority after the death");
        var atPriority = firstPriority!.Value;
        new { atPriority.Plus, atPriority.Minus, atPriority.Firings, Returns = returns, FinalZone = geist.Zone, ReturnedCounters = returnedCounters }
            .Should().BeEquivalentTo(new
            {
                Plus = plus, Minus = 3, Firings = expectedReturns, Returns = expectedReturns,
                FinalZone = withCounter ? ZoneType.Graveyard : ZoneType.Battlefield, ReturnedCounters = expectedReturns,
            });

        PriorityAction ObserveDeath(GameContext _)
        {
            if (geist.Zone == ZoneType.Graveyard)
            {
                var old = game.Game.LastKnown(original)!.Status!.Counters;
                var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                    .Count(t => t.Source == geist && t.KeywordName == keyword);
                firstPriority = (old.Count(CounterType.PlusOnePlusOne), old.Count(CounterType.MinusOneMinusOne), firings);
            }
            else
            {
                game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, ObserveDeath);
            }
            return PriorityAction.Pass;
        }
    }

    private static async Task<ICard> CastAndResolve(TestGame game, Player player, string name, string mana, ICard target)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        (await game.CastAsync(player, spell, target)).Should().BeTrue();
        await game.ResolveAsync();
        return spell;
    }

    private static AuditCase Case(SecondEffect effect) => Cases.Single(c => c.Effect == effect);

    private static IReadOnlyList<AbilityDef> ReadCitedLine(AuditCase audit)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(audit.Card)!;
        var line = CardRecords.All[card.Name].Lines.Single(l => l.ProvedBy.Contains(audit.Citation));
        if (audit.Reader is not { } family) return []; // The named Tron route uses TronLandHelper.

        var printed = PrintedLines.Of(card).Single(l => l.Number == line.Line);
        var reading = family.Read(card, printed);
        Assert.NotNull(reading);
        family.Cite(reading).Should().Be(audit.Citation);
        return family.Define(reading)?.ToArray() ?? [];
    }

    private static void RequireAdmitted(params string[] names)
    {
        var repo = EmbeddedCardRepository.Shared;
        foreach (var name in names)
        {
            var card = repo.GetByName(name);
            card.Should().NotBeNull($"{name} must be in the embedded pool");
            card!.IsAnotherPrinting.Should().BeFalse($"{name} must be canonical");
            CardRecords.Judge(card, CardRecords.All.GetValueOrDefault(card.Name)).Should().BeNull($"{name} must be fully proved");
        }
        CardPlayability.RefusedIn(names, repo, 2).Should().BeEmpty();
    }
}
