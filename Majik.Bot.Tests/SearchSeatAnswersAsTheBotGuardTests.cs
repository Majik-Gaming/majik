using FluentAssertions;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// The search's simulated seat answers what it does not search with the bot's
/// own policies. A placeholder answer there (the first candidate, X = 0, mode 0)
/// makes the search judge a different game from the one that will be played.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SearchSeatAnswersAsTheBotGuardTests
{
    [Fact]
    public void TheSearch_NeverAnswersWithAPlaceholder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        dir.Should().NotBeNull();

        var offenders = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "Majik.Bot", "Search"), "*.cs")
            .SelectMany(path => File.ReadLines(path)
                .Select(line => line.TrimStart())
                .Where(line => !line.StartsWith("//", StringComparison.Ordinal))
                .Where(line => line.Contains("DeterministicBotAgent", StringComparison.Ordinal)
                               || line.Contains("BaselineAnswers.", StringComparison.Ordinal))
                .Select(line => $"{Path.GetFileName(path)}: {line}"));

        offenders.Should().BeEmpty("a prompt the search does not search is the bot's to answer: forward it to the seat's BotPlayerAgent");
    }
}
