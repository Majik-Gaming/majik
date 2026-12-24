using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests;

/// <summary>The card filter of <c>tools/card-guards.sh</c>. These build their own filter and never set the variable.</summary>
[Trait("NotAGuard", "unit test of the filter the per-card guards share")]
public sealed class CardFilterTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    public CardFilterTests() => File.WriteAllText(_path + CardFilter.ScriptMark, "");

    public void Dispose()
    {
        File.Delete(_path);
        File.Delete(_path + CardFilter.ScriptMark);
    }

    [Fact]
    public void AListTheScriptDidNotMake_Fails()
    {
        File.Delete(_path + CardFilter.ScriptMark);
        File.WriteAllText(_path, "Forest\n");
        FluentActions.Invoking(() => CardFilter.Read(Environment()))
            .Should().Throw<InvalidOperationException>().WithMessage("*not a list of tools/card-guards.sh*");
    }

    private Dictionary<string, string> Environment(params (string Name, string Value)[] more)
    {
        var variables = new Dictionary<string, string> { [CardFilter.Variable] = _path };
        foreach (var (name, value) in more) variables[name] = value;
        return variables;
    }

    private static readonly string[] Items = ["Forest", "Grizzly Bears", "Island"];

    [Fact]
    public void WithoutTheVariable_EveryItemIsKeptInOrder()
    {
        var filter = CardFilter.Read(new Dictionary<string, string>());

        filter.IsActive.Should().BeFalse();
        filter.Of(Items, x => x).Should().Equal(Items);
        filter.OfOrFirst(Items, x => x).Should().Equal(Items);
        filter.Lists("Not A Card").Should().BeTrue("nothing is left out without a list");
    }

    [Fact]
    public void WithAList_TheListedItemsAreKeptInTheirOrder()
    {
        File.WriteAllText(_path, "\uFEFFIsland\r\n\r\nForest\r\n");
        var filter = CardFilter.Read(Environment());

        filter.IsActive.Should().BeTrue();
        filter.Of(Items, x => x).Should().Equal("Forest", "Island");
        filter.OfOrFirst(Items, x => x).Should().Equal("Forest", "Island");
    }

    [Fact]
    public void WithNoListedItem_TheFirstItemIsKept()
    {
        var filter = new CardFilter(["Mountain"]);

        filter.Of(Items, x => x).Should().BeEmpty();
        filter.OfOrFirst(Items, x => x).Should().Equal("Forest");
        filter.OfOrFirst(Array.Empty<string>(), x => x).Should().BeEmpty("a sweep of none still fails where it did");
    }

    [Theory]
    [InlineData("Adriana, Captain of the Guard")]
    [InlineData("Urza's Mine")]
    [InlineData("Fire // Ice")]
    [InlineData("Lim-Dûl's Vault")]
    [InlineData("Kongming, \"Sleeping Dragon\"")]
    public void ANameOfThePool_IsMatchedExactly(string name)
    {
        File.WriteAllText(_path, name + "\n");
        var filter = CardFilter.Read(Environment());

        filter.Lists(name).Should().BeTrue();
        filter.Names.Should().Equal(name);
        filter.Lists("Fire").Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n  \n")]
    public void AListWithNoName_Fails(string text)
    {
        File.WriteAllText(_path, text);
        FluentActions.Invoking(() => CardFilter.Read(Environment()))
            .Should().Throw<InvalidOperationException>().WithMessage("*no card name*");
    }

    [Theory]
    [InlineData("Not A Card")]
    [InlineData("Forest\nNot A Card")]
    [InlineData("forest")]
    [InlineData("Fire")]
    public void AnUnknownName_FailsAndIsNamed(string text)
    {
        File.WriteAllText(_path, text);
        var unknown = text.Split('\n')[^1];
        FluentActions.Invoking(() => CardFilter.Read(Environment()))
            .Should().Throw<InvalidOperationException>().WithMessage($"*not in the card pool*{unknown}*");
    }

    [Fact]
    public void AMissingFile_Fails()
    {
        File.Delete(_path);
        FluentActions.Invoking(() => CardFilter.Read(Environment()))
            .Should().Throw<InvalidOperationException>().WithMessage($"*{CardFilter.Variable}*no file*");
    }

    [Theory]
    [InlineData("GITHUB_ACTIONS", "true")]
    [InlineData("MAJIK_UPDATE_ENTERS_INVENTORY", "1")]
    [InlineData("MAJIK_REGEN_OPENAPI", "1")]
    public void InCI_OrWhileWritingATable_TheFilterIsRefused(string name, string value)
    {
        File.WriteAllText(_path, "Forest\n");
        FluentActions.Invoking(() => CardFilter.Read(Environment((name, value))))
            .Should().Throw<InvalidOperationException>().WithMessage($"*{name}*");
    }
}
