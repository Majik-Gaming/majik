using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Primitives;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Checks the paid cast, an opposing cast, a spell copy, and the original leaving the stack before the reward resolves.")]
public sealed class KickedCastRewardInAGameTests
{
    internal const string Head = "Whenever you cast a kicked spell";

    internal static bool Reads(TriggeredAbilityDef? frame) =>
        frame is { When: TriggerDef.SpellCast { KickedOnly: true } }
            or { If: ConditionDef.TriggeringSpellWasKicked };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Lullmage's Familiar")]
    [InlineData("Merfolk Falconer")]
    [InlineData("Bloodstone Goblin")]
    [InlineData("Hallar, the Firefletcher")]
    [InlineData("Roost of Drakes")]
    [InlineData("Rumbling Aftershocks")]
    [InlineData("Risen Riptide")]
    public async Task TheControllerGetsOnlyThePaidReward(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var (kicks, otherCaster, accept) in new[] { (0, false, true), (2, true, true), (2, false, true), (2, false, false) })
        {
            if (!accept && name != "Rumbling Aftershocks") continue;
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var source = (Permanent)game.Place(game.Alice, name);
            if (name == "Risen Riptide")
            {
                Assert.Equal("{2}{U}", source.ManaCost);
                Assert.Equal((0, 5), (source.GetEffectivePower(), source.GetEffectiveToughness()));
                Assert.Single(NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0].Abilities);
            }
            await Play(game, source, kicks, otherCaster ? game.Bob : game.Alice, accept, present: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastRiptideAndTriggerItsBaseSize(bool shipped)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 71, dave: seat);
        var you = game.Alice;
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent());
        var riptide = (Permanent)game.Place(you, "Risen Riptide", ZoneType.Hand);
        for (var i = 0; i < 9; i++) game.Place(you, "Island");
        game.SetTurn(you, turn: 2);
        var casts = game.Record<SpellCastEvent>();
        await game.PlayOnAsync(you, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);
        Assert.Single(casts, cast => cast.Spell.Card == riptide);
        Assert.Equal(ZoneType.Battlefield, riptide.Zone);

        var relic = game.Place(you, "Skyclave Relic", ZoneType.Hand);
        var powers = new List<int>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(_ => powers.Add(riptide.GetEffectivePower()));

        await game.PlayOnAsync(you, turn: 3, lastTurn: 3).WaitAsync(HangGuard.Bound);

        Assert.True(Assert.IsType<StackSpell>(Assert.Single(casts, cast => cast.Spell.Card == relic).Spell).WasKicked);
        Assert.Contains(5, powers);
        Assert.Equal(0, riptide.GetEffectivePower());
    }

    internal static async Task<bool?> Asked(CardEntity card, string line)
    {
        if (!line.StartsWith(Head + ", you may ", StringComparison.Ordinal)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Abilities.OfType<TriggeredAbilityDef>()
                .Any(frame => frame.Optional && frame.When is TriggerDef.SpellCast { KickedOnly: true }) != true)
            return null;

        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, card.Name);
        await Play(game, source, 1, game.Alice, accept: false, present: true);
        return game.Script(game.Alice).YesNoAsked.Count > 0;
    }

    internal static string? Witness(TriggeredAbilityDef? frame) => !Reads(frame) ? null : frame!.Effect switch
    {
        EffectDef.GainLife => "Lullmage's Familiar",
        EffectDef.LibraryLook => "Merfolk Falconer",
        EffectDef.CreateCreatureTokens => "Roost of Drakes",
        EffectDef.DealDamage => "Rumbling Aftershocks",
        EffectDef.Sequence { Steps: [EffectDef.PutCounters, EffectDef.DealDamage] } => "Hallar, the Firefletcher",
        EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] } => "Bloodstone Goblin",
        _ => null,
    };

    internal static async Task PlayReading(TestGame game, string name, TriggeredAbilityDef? frame)
    {
        await Play(game, PutSource(game, name, frame), 2, game.Alice, accept: true, present: true);
        using var plain = Table.New(deck: ScenarioKit.Library);
        await Play(plain, PutSource(plain, name, frame), 0, plain.Alice, accept: true, present: true);
    }

    private static Permanent PutSource(TestGame game, string name, TriggeredAbilityDef? frame)
    {
        var builder = name is "Roost of Drakes" or "Rumbling Aftershocks"
            ? CardDefinition.Enchantment(name, "{2}")
            : CardDefinition.Creature(name, "{2}", 2, 2);
        if (frame is not null) builder.WithAbility(frame);
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice));
    }

    internal static async Task Play(TestGame game, Permanent source, int kicks, Player caster, bool accept, bool present)
    {
        var you = Assert.IsType<Player>(source.Controller);
        var others = game.Players.Where(player => player != you).ToArray();
        var foe = others[^1];
        var life = game.Players.ToDictionary(seat => seat, seat => seat.LifeTotal);
        var library = you.Zones.Library.GetCards().ToArray();
        var originalPower = source.GetEffectivePower();
        var originalToughness = source.GetEffectiveToughness();
        var hallmark = source.Name == "Hallar, the Firefletcher";
        if (hallmark)
        {
            using (game.Game.EnterScope()) source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        }
        game.Script(you).QueueTargets([foe]);
        game.Script(you).QueueYesNo(accept);
        var expected = kicks > 0 && caster == you && present;
        await Cast(game, caster, kicks);
        int Firings() => game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().Count(ability => ability.Source == source);
        Assert.Equal(expected ? 1 : 0, Firings());
        using (game.Game.EnterScope())
        {
            var original = Assert.Single(game.Services.Stack.GetAll().OfType<StackSpell>());
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, you);
            var copy = Assert.Single(game.Services.Stack.GetAll().OfType<StackSpell>(), spell => spell.IsCopy);
            Assert.Equal(kicks, copy.Kicks.Total);
            Assert.Equal(expected ? 1 : 0, Firings());
            Fx.Counter(game.Services.Stack, copy);
            Fx.Counter(game.Services.Stack, original);
        }
        await game.ResolveAsync();

        switch (source.Name)
        {
            case "Lullmage's Familiar":
                Assert.Equal(life[you] + (expected ? 2 : 0), you.LifeTotal);
                break;
            case "Merfolk Falconer":
                Assert.Equal(expected ? library.Skip(2).Concat(library.Take(2)) : library, you.Zones.Library.GetCards());
                break;
            case "Bloodstone Goblin":
                Assert.Equal(originalPower + (expected ? 1 : 0), source.GetEffectivePower());
                Assert.Equal(originalToughness + (expected ? 1 : 0), source.GetEffectiveToughness());
                Assert.Equal(expected, source.HasEffectiveKeyword("Menace"));
                break;
            case "Hallar, the Firefletcher":
                Assert.Equal(expected ? 3 : 2, source.Counters.Count(CounterType.PlusOnePlusOne));
                Assert.All(others, seat => Assert.Equal(life[seat] - (expected ? 3 : 0), seat.LifeTotal));
                break;
            case "Roost of Drakes":
                var drakes = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
                Assert.Equal(expected ? 1 : 0, drakes.Length);
                Assert.All(drakes, CheckDrake);
                break;
            case "Risen Riptide":
                Assert.Equal((expected ? 5 : originalPower, originalToughness),
                    (source.GetEffectivePower(), source.GetEffectiveToughness()));
                using (game.Game.EnterScope()) game.Services.Effects.ExpireEndOfTurn();
                Assert.Equal((originalPower, originalToughness), (source.GetEffectivePower(), source.GetEffectiveToughness()));
                break;
            case "Rumbling Aftershocks":
                Assert.Equal(life[foe] - (expected && accept ? kicks : 0), foe.LifeTotal);
                break;
            default:
                throw new InvalidOperationException($"No reward proof for {source.Name}.");
        }
    }

    internal static void CheckDrake(Permanent token)
    {
        Assert.Equal((2, 2), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.True(token.HasEffectiveKeyword("Flying"));
        Assert.True(CurrentCharacteristics.HasSubtype(token, CardSubtype.Drake));
        Assert.Equal(ManaColor.Blue, Assert.Single(token.GetEffectiveColors()));
    }

    internal static async Task Cast(TestGame game, Player caster, int kicks)
    {
        var definition = CardDefinition.Artifact("Fixture kicked spell", "{1}");
        definition.WithAbility(new KickerDef("{2}", Repeatable: true));
        var card = (Card)game.Place(caster, DefinitionBuild.Build(definition.Build(), caster), ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, $"{{{1 + 2 * kicks}}}");
        Assert.True(await game.ActAsync(caster,
            new PriorityAction.CastSpell(card, [], AdditionalCosts: kicks == 0
                ? [] : [new MultikickerAdditionalCost(card, ManaCost.Parse("2"), kicks)])));
    }
}
