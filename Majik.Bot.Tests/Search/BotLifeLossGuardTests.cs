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
        NamedCardFactory.GeneratedDefinitionNames.Order(StringComparer.Ordinal);

    private static int Lost(TestGame game, ICard source, IReadOnlyList<EffectDef> effects)
    {
        var probe = new LibraryTakeProbe(game.Alice, source, X: 0, game.Context(game.Alice), []);
        return Math.Max(0, -effects.Sum(e => e.LifeChange(probe, game.Alice)));
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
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
            Check(name, "cast", () => Lost(game, card, effects),
                () => LifeLossRule.RefusesCast(game.Context(game.Alice), game.Alice, card, definition, free: false));

            if (isSpell || !card.Abilities.OfType<ActivatedAbility>().Any(a => a.Definition is ActivatedAbilityDef { Effect: var taking } && taking.TakesLife()))
                continue;
            var permanent = game.Place(game.Alice, name);
            foreach (var ability in permanent.Abilities.OfType<ActivatedAbility>())
            {
                if (ability.Definition is not ActivatedAbilityDef { Effect: var effect }) continue;
                var action = new PriorityAction.ActivateAbility(ability, [], false);
                Check(name, "activation", () =>
                    {
                        var lost = Lost(game, permanent, [effect]);
                        return lost == 0 ? 0 : lost + BotLifePolicy.LifePaidBy(action);
                    },
                    () => LifeLossRule.Refuses(game.Context(game.Alice), game.Alice, action));
            }
        }

        wrong.Should().BeEmpty();
        judged.Should().Contain(["Night's Whisper", "Reckless Spite", "Phyrexian Rager"]);
        judged.Count.Should().BeGreaterThanOrEqualTo(Judged, "the count of definitions the guard covers only grows");

        void Check(string name, string how, Func<int> loses, Func<bool> refuses)
        {
            var lost = loses();
            if (lost == 0) return;
            judged.Add(name);
            // The life total the loss just kills from. A loss that follows the total ("half your life", CR 107.1a) is read
            // again at the total it is judged at.
            for (game.Alice.LifeTotal = lost; loses() < game.Alice.LifeTotal; game.Alice.LifeTotal = lost) lost = loses();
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
        "OptionalDiscardDraw", "OptionalBehold", "GivePromisedCardGift", "DiscardThenDraw", "Conditional",
        "PayAnyColoredManaForReflexiveDamage",
        // It gives an ability: resolving it carries out none of that ability's instructions (CR 113.2c).
        "GrantQuotedThisTurn",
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
    [Trait("ReleaseCohort", "check")]
    public void AnInstructionThatCarriesOutAnother_SaysWhatItDoesToALifeTotal()
    {
        var silent = typeof(EffectDef).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(EffectDef)) && !type.IsAbstract)
            .Where(type => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                // Every record has InnerEffects: it names what the other properties hold.
                .Any(property => property.Name != nameof(EffectDef.InnerEffects) && CarriesInstructions(property.PropertyType)))
            .Where(type => !Says(type) && !Unread.Contains(type.Name))
            .Select(type => type.Name);

        silent.Should().BeEmpty("each overrides TakesLife and LifeChange, or is listed as unread with its reason");
    }

    // What takes life from a player, by any of the engine's ways: loss, payment, damage.
    private static readonly System.Text.RegularExpressions.Regex Taking =
        new("^(LoseLife|PayLife|set_LifeTotal|DealTogether\\w*|Deal\\w*Damage\\w*|DamageFor\\w*)$");

    private static readonly HashSet<string> UnreadTaking =
    [
        // Only opponents, and by an amount only the firing knows; at the next end step, and only opponents.
        "ExileTopForPlay",
    ];

    private static IEnumerable<MethodBase> Code(Type type)
    {
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly;
        // Async bodies and closures are nested types of their own.
        return type.GetMethods(Own).Concat(type.GetNestedTypes(Own)
            .Where(nested => !nested.IsSubclassOf(typeof(EffectDef))).SelectMany(Code));
    }

    private static bool Takes(MethodBase method) =>
        CompiledCode.Instructions(method)
            .Where(i => i.Op == System.Reflection.Emit.OpCodes.Call || i.Op == System.Reflection.Emit.OpCodes.Callvirt)
            .Select(i => method.Module.ResolveMethod(i.Token, method.DeclaringType!.GetGenericArguments(),
                method.IsGenericMethodDefinition ? method.GetGenericArguments() : null))
            .Any(called => Taking.IsMatch(called!.Name));

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public void AnInstructionThatTakesLife_SaysHowMuch()
    {
        var taking = typeof(EffectDef).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(EffectDef)) && !type.IsAbstract)
            .Where(type => Code(type).Any(Takes)).ToList();

        taking.Select(type => type.Name).Should().Contain(["LoseLife", "DealDamage", "DivideDamage"]);
        taking.Where(type => !Says(type) && !UnreadTaking.Contains(type.Name)).Select(type => type.Name)
            .Should().BeEmpty("each overrides TakesLife and LifeChange, or is listed as unread with its reason");
        UnreadTaking.Should().BeSubsetOf(taking.Where(type => !Says(type)).Select(type => type.Name));
    }
}
