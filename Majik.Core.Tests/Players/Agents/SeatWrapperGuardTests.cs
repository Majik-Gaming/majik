using FluentAssertions;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Players.Agents;

/// <summary>
/// A wrapper around a seat keeps every role of the seat inside it: it is made by
/// <see cref="SeatProxies"/>, or, written as a class, declares <c>IEntryDecisionAgent</c> when it can
/// hold a bot. A wrapper of <c>IPlayerAgent</c> alone made the full-game gate's bots answer "as this
/// enters" choices by another route than the client's bot.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SeatWrapperGuardTests
{
    private const string Factory = "Majik.TestSupport/SeatProxies.cs";

    // Types a member can be declared as and hold a bot.
    private static readonly string[] CanHoldABot =
        ["IPlayerAgent", "IEntryDecisionAgent", "BotPlayerAgent", "SearchAgent", "RecordingPlayerAgent", "ScriptedPlayerAgent"];

    // Classes that hold an agent and drop no role of it.
    private static readonly Dictionary<string, string> Exempt = new(StringComparer.Ordinal)
    {
        ["Majik.Core/Decisions/ChannelAgent.cs:ChannelAgent"] = "asks the channel, which puts the question to the agent's own roles",
        ["Majik.Bot.Tests/Search/ResumedStepTests.cs:Seat"] = "asks its Declarer for the attack declaration only",
    };

    [Fact]
    public void NoWrapperOfASeat_DropsARole()
    {
        var tree = Ratchet.Working;
        var found = tree.FilesContaining("", ".cs", "IPlayerAgent")
            .Where(path => path != Factory)
            .SelectMany(path => Dropping(path, tree.Read(path)!))
            .Where(wrapper => !Exempt.ContainsKey($"{wrapper.Path}:{wrapper.Type}"))
            .Select(wrapper => $"{wrapper.Path}:{wrapper.Line}: {wrapper.Type} drops a seat role")
            .ToList();

        found.Should().BeEmpty(
            "wrap a seat with SeatProxies.Over<TProxy>(inner); a class that holds an agent declares "
            + "IEntryDecisionAgent and forwards it (IEntryDecisionAgent.DecideEntryAsync)");
    }

    [Theory]
    [InlineData("class W { void M() { var p = DispatchProxy.Create<IPlayerAgent, R>(); } }")]
    [InlineData("class W : DispatchProxy { void M() { var p = Create<Majik.Core.Players.Agents.IPlayerAgent, W>(); } }")]
    [InlineData("class W : IPlayerAgent { private IPlayerAgent _inner; }")]
    [InlineData("class W : StubAgent, IPlayerAgent { public BotPlayerAgent? Inner { get; set; } }")]
    [InlineData("sealed class W(IPlayerAgent inner) : StubAgent, IPlayerAgent;")]
    [InlineData("class W : IPlayerAgent { private RecordingPlayerAgent _inner; }")]
    [InlineData("class W : IPlayerAgent { private ScriptedPlayerAgent _inner; }")]
    [InlineData("class W : StubAgent { private BotPlayerAgent _inner; }")]
    [InlineData("class W : DelegatingAgent { private IPlayerAgent _inner; }")]
    [InlineData("class W : IPlayerAgent { private Dictionary<Player, IPlayerAgent> _seats; }")]
    public void TheGuard_SeesAWrapperThatDropsARole(string source) =>
        Dropping("a.cs", source).Should().ContainSingle();

    [Theory]
    [InlineData("class W { void M() { var p = SeatProxies.Over<R>(bot); } }")]
    [InlineData("class W : IPlayerAgent, IEntryDecisionAgent { private IPlayerAgent _inner; }")]
    [InlineData("class W(ScriptedAgent script) : StubAgent, IPlayerAgent;")]
    public void TheGuard_PassesAWrapperThatKeepsThem(string source) =>
        Dropping("a.cs", source).Should().BeEmpty();

    /// <summary>The source location and type of each wrapper that drops a role.</summary>
    private static IEnumerable<(string Path, int Line, string? Type)> Dropping(string path, string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        foreach (var create in root.DescendantNodes().OfType<GenericNameSyntax>()
                     .Where(n => n.Identifier.ValueText == "Create" && n.TypeArgumentList.Arguments.Count == 2
                         && Simple(n.TypeArgumentList.Arguments[0]) == "IPlayerAgent"))
        {
            yield return (path, create.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                create.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText);
        }

        foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var bases = type.BaseList?.Types.Select(b => Simple(b.Type)).ToList() ?? [];
            // A seat: the interface, or an agent class it derives from (StubAgent, DelegatingAgent).
            if (!bases.Any(b => b.EndsWith("Agent", StringComparison.Ordinal)) || bases.Contains("IEntryDecisionAgent")) continue;
            var members = type.Members.OfType<FieldDeclarationSyntax>().Select(f => f.Declaration.Type)
                .Concat(type.Members.OfType<PropertyDeclarationSyntax>().Select(p => p.Type))
                .Concat(type.ParameterList?.Parameters.Select(p => p.Type!) ?? []);
            if (members.Any(member => member.DescendantNodesAndSelf().OfType<SimpleNameSyntax>()
                    .Any(name => CanHoldABot.Contains(name.Identifier.ValueText))))
                yield return (path, type.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1, type.Identifier.ValueText);
        }
    }

    private static string Simple(TypeSyntax type) => type switch
    {
        NullableTypeSyntax nullable => Simple(nullable.ElementType),
        QualifiedNameSyntax qualified => Simple(qualified.Right),
        AliasQualifiedNameSyntax alias => Simple(alias.Name),
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => type.ToString(),
    };
}
