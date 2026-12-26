using System.Reflection;
using Majik.Bot.Heuristic;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// #6454 — a defined instant or sorcery that only boosts creatures is one the bot
/// can read (<see cref="Majik.Core.Game.SpellDefinition.Effect"/>): a new wording of a
/// pump would otherwise be cast again with no one to help.
/// </summary>
[Trait("Category", "Guard")]
public sealed class PumpSpellsAreJudgedTests
{
    [Fact]
    public void EveryDefinedPumpSpell_WithOnlyOpposingCreatures_IsHeld()
    {
        var pumps = typeof(CardDefinition).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .Select(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<CardDefinition>()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: var effect } && OnlyBoosts(effect))
            .Select(d => d.Name)
            .ToList();

        using var game = new TestGame();
        game.Place(game.Bob, "Hill Giant");
        var context = game.Context(game.Alice);
        var unread = pumps
            .Where(name => !Majik.Bot.Search.EmptySpellRule.DoesNothing(context, game.Alice,
                game.Place(game.Alice, name, ZoneType.Hand), free: false))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(pumps.Count >= 17, $"only {pumps.Count} pump definitions found");
        Assert.True(unread.Count == 0, "Pump offered with only opposing creatures: " + string.Join(", ", unread));
    }

    // #6423 — the signs of the definition say whom a pump is for (CR 613.4c): the bot aims a shrinking one at an
    // opposing creature and holds it with only its own.
    [Theory]
    [InlineData("Dark Deed", true)]
    [InlineData("Shrink", true)]
    [InlineData("Howling Fury", false)]
    [InlineData("Iron Will", false)]
    [InlineData("Feral Ferocity", false)]
    [InlineData("Qilin's Blessing", false)]
    [InlineData("Wielding the Green Dragon", false)]
    public void ASignedPump_IsForTheSideItsNumbersSay(string name, bool harmful)
    {
        foreach (var opposing in new[] { true, false })
        {
            using var game = new TestGame();
            var (side, other) = opposing ? (game.Bob, game.Alice) : (game.Alice, game.Bob);
            var giant = (Permanent)game.Place(side, "Hill Giant");
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, "{3}{W}{B}{G}");
            if (CurrentCharacteristics.HasType(spell, CardType.Sorcery)) game.SetTurn(game.Alice);
            else
            {
                // An instant of this kind waits for blocks (CR 509.1h). The blocker has shroud, so only the giant can be the target.
                var blocker = (Permanent)game.Place(other, "Deadly Insect");
                game.SetTurn(side, StepStateType.DeclareBlockers);
                LiveAttack.Declare(side, other, giant);
                LiveAttack.Block(blocker, giant);
            }
            var context = game.Context(game.Alice);

            var request = TargetRequest.For(TargetSpec.CreaturePermanent);
            Assert.Equal(harmful ? TargetPolarity.Harmful : TargetPolarity.Beneficial,
                TargetEffect.OfSpell(spell, request, 0, 1).Polarity);
            Assert.Equal(opposing == harmful, LegalActionEnumerator.ForPriority(context, game.Alice)
                .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, spell)));
        }
    }

    [Fact]
    public async Task APumpIsHeldWhenAnUnrelatedCastTriggerIsOnTheBattlefield()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Counterbalance");
        game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Howling Fury", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{B}");
        game.SetTurn(game.Alice);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1));

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        Assert.False(action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell));
    }

    private static bool OnlyBoosts(EffectDef effect) => effect switch
    {
        EffectDef.ModifyPt { Power.Printed: int power, Toughness.Printed: int toughness } =>
            power >= 0 && toughness >= 0 && (power > 0 || toughness > 0),
        EffectDef.GrantKeywords => true,
        EffectDef.Sequence sequence => sequence.Steps.All(OnlyBoosts),
        _ => false,
    };
}
