using System.Reflection;
using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// Every definition whose spell, entry or activated ability takes a fixed or counted amount of its controller's life
/// is held by the bot at that much life and still offered at one more (CR 704.5a), and the bot reads each instruction
/// that takes life.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BotLifeLossGuardTests
{
    private const int Much = 500;

    private static IEnumerable<string> DefinedCards() =>
        typeof(EffectDef).Assembly.GetTypes()
            .Where(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static) is not null)
            .SelectMany(t => t.GetCustomAttributes<CardNameAttribute>().Select(a => a.Name))
            .Distinct().Order(StringComparer.Ordinal);

    private static int Lost(TestGame game, ICard source, IReadOnlyList<EffectDef> effects)
    {
        var probe = new LibraryTakeProbe(game.Alice, source, X: 0, game.Context(game.Alice), []);
        return Math.Max(0, -effects.Sum(e => e.LifeChange(probe, game.Alice)));
    }

    [Fact]
    public void EveryDefinitionThatTakesItsControllersLife_IsHeldAtThatMuch_AndOfferedAtOneMore()
    {
        var names = DefinedCards().ToList();
        names.Should().HaveCountGreaterThan(500);
        using var game = new TestGame(alice: new(Life: Much));
        var wrong = new List<string>();
        var judged = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            var ctx = game.Context(game.Alice);
            var definition = ctx.SpellDefinitions?.Invoke(card, game.Alice);
            var isSpell = card.HasType(CardType.Instant) || card.HasType(CardType.Sorcery);
            List<EffectDef> effects = isSpell
                ? definition?.Effect is { } spell ? [spell] : []
                : [.. card.Abilities.OfType<TriggeredAbility>().Select(t => t.MandatoryEntryEffect).OfType<EffectDef>()];
            Check(name, "cast", Lost(game, card, effects),
                () => LifeLossRule.RefusesCast(game.Context(game.Alice), game.Alice, card, definition, free: false));

            if (isSpell || !card.Abilities.OfType<ActivatedAbility>().Any(a => a.Definition is ActivatedAbilityDef { Effect: var taking } && taking.TakesLife()))
                continue;
            var permanent = game.Place(game.Alice, name);
            foreach (var ability in permanent.Abilities.OfType<ActivatedAbility>())
            {
                if (ability.Definition is not ActivatedAbilityDef { Effect: var effect }) continue;
                var action = new PriorityAction.ActivateAbility(ability, [], false);
                var lost = Lost(game, permanent, [effect]);
                Check(name, "activation", lost == 0 ? 0 : lost + BotLifePolicy.LifePaidBy(action),
                    () => LifeLossRule.Refuses(game.Context(game.Alice), game.Alice, action));
            }
        }

        wrong.Should().BeEmpty();
        judged.Should().Contain(["Night's Whisper", "Reckless Spite", "Phyrexian Rager"]);
        judged.Count.Should().BeGreaterThanOrEqualTo(Judged, "the count of definitions the guard covers only grows");

        void Check(string name, string how, int lost, Func<bool> refuses)
        {
            if (lost == 0) return;
            judged.Add(name);
            game.Alice.LifeTotal = lost;
            if (!refuses()) wrong.Add($"{name} ({how}): offered at {lost} life");
            game.Alice.LifeTotal = lost + 1;
            if (refuses()) wrong.Add($"{name} ({how}): held at {lost + 1} life");
            game.Alice.LifeTotal = Much;
        }
    }

    private const int Judged = 32;

    // An X spell is sized instead: the largest X that leaves the bot alive.
    [Theory]
    [InlineData("Earthquake", 5, 4)]
    [InlineData("Earthquake", 30, 13)]
    [InlineData("Fault Line", 5, 4)]
    [InlineData("Hurricane", 5, 4)]
    [InlineData("Squall Line", 5, 4)]
    [InlineData("Delete", 5, 4)]
    public void AnXThatDamagesTheBot_IsSizedBelowItsLife(string name, int life, int x)
    {
        using var game = new TestGame(alice: new(Life: life));
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var ctx = game.Context(game.Alice);

        LifeLossRule.CapX(ctx, game.Alice, card, ctx.SpellDefinitions!(card, game.Alice), 13).Should().Be(x);
    }

    // An instruction that takes life, or carries another out, says what it does to a life total.
    private static readonly HashSet<string> Unread =
    [
        // Offered ("you may"), so judged when asked; a gift to the opponent it was promised to; a draw, and no other.
        "OptionalDiscardDraw", "OptionalBehold", "GivePromisedCardGift", "DiscardThenDraw", "ConditionalDraw",
        "PayAnyColoredManaForReflexiveDamage",
    ];

    private static bool CarriesInstructions(Type type) =>
        type == typeof(EffectDef) || type.IsSubclassOf(typeof(EffectDef))
        || type == typeof(ModeDef)
        || (type.IsGenericType && type.GetGenericArguments().Any(CarriesInstructions));

    private static bool Says(Type effect)
    {
        for (var type = effect; type != typeof(EffectDef) && type is not null; type = type.BaseType)
            if (type.GetMethod(nameof(EffectDef.LifeChange),
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) is not null)
                return true;
        return false;
    }

    [Fact]
    public void AnInstructionThatCarriesOutAnother_SaysWhatItDoesToALifeTotal()
    {
        var silent = typeof(EffectDef).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(EffectDef)) && !type.IsAbstract)
            .Where(type => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Any(property => CarriesInstructions(property.PropertyType)))
            .Where(type => !Says(type) && !Unread.Contains(type.Name))
            .Select(type => type.Name);

        silent.Should().BeEmpty("each overrides TakesLife and LifeChange, or is listed as unread with its reason");
    }
}
