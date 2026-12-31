using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// The bot reads what an instruction takes from a library from its record (<see cref="EffectDef.CardsTakenFromLibrary"/>):
/// an instruction that draws, or that carries out another instruction, says it, or the bot can draw itself out through it.
/// </summary>
[Trait("Category", "Guard")]
public sealed class LibraryTakeGuardTests
{
    // Offered ("you may"), so judged when asked; a gift to the opponent it was promised to; or it gives an ability and
    // resolving it carries out none of that ability's instructions (CR 113.2c).
    private static readonly HashSet<string> Unread =
        ["OptionalDiscardDraw", "OptionalHandRedraw", "OptionalBehold", "GivePromisedCardGift", "GrantQuotedThisTurn"];

    private static bool CarriesInstructions(Type type) =>
        type == typeof(EffectDef) || type.IsSubclassOf(typeof(EffectDef))
        || type == typeof(ModeDef)
        || (type.IsGenericType && type.GetGenericArguments().Any(CarriesInstructions));

    private static bool Says(Type effect)
    {
        for (var type = effect; type != typeof(EffectDef) && type is not null; type = type.BaseType)
            if (type.GetMethod(nameof(EffectDef.CardsTakenFromLibrary),
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) is not null)
                return true;
        return false;
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public void AnInstructionThatCarriesOutAnother_SaysWhatItTakes()
    {
        var silent = typeof(EffectDef).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(EffectDef)) && !type.IsAbstract)
            .Where(type => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                // Every record has InnerEffects: it names what the other properties hold.
                .Any(property => property.Name != nameof(EffectDef.InnerEffects) && CarriesInstructions(property.PropertyType)))
            .Where(type => !Says(type) && !Unread.Contains(type.Name))
            .Select(type => type.Name);

        silent.Should().BeEmpty("each overrides CardsTakenFromLibrary, or is listed as unread with its reason");
    }

    [Fact]
    public void AnInstructionThatDraws_SaysWhatItTakes()
    {
        var draws = new Regex(@"\bFx\.(DrawCards|Connive)Async\(");
        var folder = Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "Definitions");
        var silent = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file) is var text && draws.IsMatch(text)
                && !text.Contains(nameof(EffectDef.CardsTakenFromLibrary), StringComparison.Ordinal)
                // A keyword action says it in its own case, which the shared record reads.
                && !text.Contains("override int CardsDrawn(", StringComparison.Ordinal))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => !Unread.Contains(name!));

        silent.Should().BeEmpty();
    }
}
