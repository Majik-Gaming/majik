using System.Runtime.CompilerServices;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #6234 — a restriction "this turn" is <see cref="Majik.Core.Definitions.EffectDef.RestrictCombat"/> or a shape built on it,
/// not a factory's or a template's own registration. The files below still register one by hand; the list only shrinks
/// (Majik-Gaming/majik#6193 moves them).
/// </summary>
[Trait("Category", "Guard")]
public sealed class CombatRestrictionThisTurnSourceGuardTests
{
    private static readonly string[] ByHand =
    [
        "Factories/BriaRiptideRogueFactory.cs",
        "Factories/DemonicDreadFactory.cs",
        "Factories/DistortionStrikeFactory.cs",
        "Factories/EarthshakerKhenraFactory.cs",
        "Factories/FrenziedGoblinFactory.cs",
        "Factories/KappaCannoneerFactory.cs",
        "Factories/OrimSChantFactory.cs",
        "Factories/RazzleDazzlerFactory.cs",
        "Factories/SlipThroughSpaceFactory.cs",
        "Factories/SunderingEruptionFactory.cs",
        "Factories/WeddingInvitationFactory.cs",
        "Factories/WhirlerRogueFactory.cs",
        "SpellTemplates/Templates/Misc/StubBindTemplates.cs",
    ];

    [Fact]
    public void NoNewFactoryOrTemplateRegistersARestrictionItself()
    {
        var root = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "Majik.Core", "CardData");
        var found = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("RuleEffects.Cant(", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

        found.Should().Equal(ByHand.Order(StringComparer.Ordinal),
            "use EffectDef.RestrictCombat; delete the entry of a file that no longer registers one");
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
