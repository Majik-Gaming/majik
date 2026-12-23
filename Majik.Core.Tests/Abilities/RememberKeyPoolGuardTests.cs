using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>CR 603.5: which cards of the pool ask a "you may" whose answer may be remembered.</summary>
[Trait("Category", "Guard")]
public sealed class RememberKeyPoolGuardTests
{
    /// <summary>The question of a keyed ability is a whole printed line's instruction. A prompt worded short of
    /// its line ("draw a card" for "draw a card. If you do, ...") would remember more than the player was asked.</summary>
    [Fact]
    public void EveryKeyInThePool_ComesFromAPrintedLineThatMayBeRemembered()
    {
        var wrong = new List<string>();
        var keyed = 0;
        foreach (var entity in EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue))
        {
            if (entity.OracleText?.Contains("you may", StringComparison.OrdinalIgnoreCase) != true) continue;
            using var game = new TestGame();
            var abilities = game.Game.CreateCard(game.Alice, entity.Name).Abilities.OfType<TriggeredAbility>()
                .Where(a => a.OptionalPrompt is { } prompt && a.RememberKey(prompt, prompt) is not null).ToList();
            if (abilities.Count == 0) continue;
            keyed += abilities.Count;
            var printed = OptionalTriggerBinder.TriggerLines(entity.OracleText)
                .Where(OptionalTriggerBinder.IsOptional)
                .Select(line => OptionalTriggerBinder.PromptFor(entity.Name, line))
                .Where(prompt => prompt.Rememberable)
                .Select(prompt => prompt.Question)
                .ToList();
            if (abilities.Any(a => !printed.Remove(a.OptionalPrompt!.Value.Question))) wrong.Add(entity.Name);
        }

        wrong.Should().BeEmpty();
        keyed.Should().BeGreaterThan(0);
    }
}
