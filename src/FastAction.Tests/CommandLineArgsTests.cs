using FastAction.Services;
using Xunit;

namespace FastAction.Tests;

public sealed class CommandLineArgsTests
{
    [Fact]
    public void Split_KeepsQuotedValuesTogether() =>
        Assert.Equal(["C:\\my folder", "--flag"], CommandLineArgs.Split("\"C:\\my folder\"  --flag"));

    [Fact]
    public void Split_LeavesOrdinaryBackslashesAlone() =>
        Assert.Equal([@"C:\a\b\", @"\\server\share"], CommandLineArgs.Split(@"C:\a\b\ \\server\share"));

    [Fact]
    public void Split_RejectsAnUnclosedQuote() =>
        Assert.Throws<FormatException>(() => CommandLineArgs.Split("\"C:\\my folder"));

    [Theory]
    [InlineData("plain")]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData(@"C:\my folder\")]
    [InlineData("say \"hi\"")]
    [InlineData(@"back\""slash")]
    [InlineData(@"trailing\\")]
    public void JoinThenSplit_ReturnsTheSameArguments(string arg)
    {
        List<string> args = ["-NoProfile", arg, "last"];

        Assert.Equal(args, CommandLineArgs.Split(CommandLineArgs.Join(args)));
    }
}
