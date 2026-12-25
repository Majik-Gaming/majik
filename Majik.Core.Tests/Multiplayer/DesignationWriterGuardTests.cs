using System.Reflection;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using EngineGame = Majik.Core.Game.Game;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 726.3, 727.3. One mechanism writes the monarch and the initiative.</summary>
[Trait("Category", "Guard")]
public sealed class DesignationWriterGuardTests
{
    private const BindingFlags Everything =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    [Fact]
    public void AllChangesUseTheOneDesignationWriter()
    {
        foreach (var designation in new[] { nameof(EngineGame.Monarch), nameof(EngineGame.Initiative) })
            Assert.Null(typeof(EngineGame).GetProperty(designation)!.SetMethod);
        Assert.DoesNotContain(typeof(Player).GetMembers(Everything), member =>
            member.Name is "Monarch" or "IsMonarch" or "IsTheMonarch"
                or "Initiative" or "HasInitiative" or "HasTheInitiative");
        Assert.True(typeof(PlayerDesignation).GetProperty("Holder", Everything)!.SetMethod!.IsPrivate);
        // Only Game reaches a designation.
        Assert.All(typeof(EngineGame).GetFields(Everything).Where(f => f.FieldType == typeof(PlayerDesignation)),
            field => Assert.True(field.IsPrivate, field.Name));
        Assert.All(typeof(EngineGame).GetProperties(Everything).Where(p => p.PropertyType == typeof(PlayerDesignation)),
            property => Assert.True(property.GetMethod!.IsPrivate, property.Name));

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Majik.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var sources = Directory.EnumerateFiles(Path.Combine(root.FullName, "Majik.Core", "Game"), "*.cs",
                SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Select(source => CSharpSyntaxTree.ParseText(source).GetRoot())
            .ToArray();

        var gameFolder = Path.Combine(root.FullName, "Majik.Core", "Game") + Path.DirectorySeparatorChar;
        Assert.All(Directory.EnumerateFiles(Path.Combine(root.FullName, "Majik.Core"), "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"partial class Game\b")),
            file => Assert.StartsWith(gameFolder, file, StringComparison.Ordinal));

        var assignments = sources
            .Where(source => source.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Any(type => type.Identifier.ValueText == nameof(PlayerDesignation)))
            .SelectMany(source => source.DescendantNodes().OfType<AssignmentExpressionSyntax>())
            .Where(assignment => assignment.Left.ToString() is "Holder" or "this.Holder");
        var writer = Assert.Single(assignments).FirstAncestorOrSelf<MethodDeclarationSyntax>();
        Assert.Equal("Set", writer?.Identifier.ValueText);

        // Every call named Give in the Game folder, "x.Give(...)" and "x?.Give(...)" alike: only
        // Game reaches a designation (above), and every partial file of Game lives there.
        var givers = sources
            .SelectMany(source => source.DescendantNodes().OfType<InvocationExpressionSyntax>())
            .Where(call => call.Expression switch
            {
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText == "Give",
                MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText == "Give",
                _ => false,
            })
            .Select(call => call.FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText)
            .Order()
            .ToArray();
        Assert.Equal(new[] { nameof(EngineGame.BecomeMonarch), nameof(EngineGame.TakeInitiative) }, givers);
    }

    [Fact]
    public async Task TransfersKeepOneListenerSetPerDesignation()
    {
        using var table = new TestGame(carol: new(), dave: new(), erin: new());
        var game = table.Game;
        var triggers = table.Services.Triggers;
        // With no dungeon to enter, the initiative's ventures register nothing of their own.
        foreach (var player in table.Players) player.Venture.SetOutsideTheGame([]);
        var baseline = triggers.RegisteredCount;
        for (var transfer = 0; transfer < 1_000; transfer++)
        {
            var holder = table.Players[transfer % table.Players.Count];
            Assert.True(game.BecomeMonarch(holder));
            Assert.False(game.BecomeMonarch(holder));
            Assert.True(game.TakeInitiative(holder));
            Assert.True(game.TakeInitiative(holder));
            // The monarch's two abilities and the initiative's three (CR 726.2, 727.2).
            Assert.Equal(baseline + 5, triggers.RegisteredCount);
        }

        var leaving = game.Monarch!;
        table.SetTurn(leaving);
        foreach (var player in table.Players.Where(player => player != leaving))
            game.PreventBecomingMonarchThisTurn(player);

        game.Leave(leaving, LeaveReason.Conceded);
        Assert.Null(game.Monarch);
        Assert.NotNull(game.Initiative);
        Assert.NotSame(leaving, game.Initiative);
        Assert.Equal(baseline + 3, triggers.RegisteredCount);

        table.SetTurn(table.Players.First(player => !player.HasLost));
        await table.BeginStepAsync(StepStateType.End);
        Assert.Equal(0, triggers.PendingCount);
    }
}
