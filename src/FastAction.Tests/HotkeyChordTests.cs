using FastAction.Models;
using Xunit;

namespace FastAction.Tests;

public sealed class HotkeyChordTests
{
    [Fact]
    public void TryParse_ReadsModifiersAndKey()
    {
        var chord = new HotkeyConfig { Modifiers = ["win", "Shift"], Key = "space" };

        Assert.True(HotkeyChord.TryParse(chord, out var modifiers, out var key));
        Assert.Equal(HotkeyChord.ModWin | HotkeyChord.ModShift, modifiers);
        Assert.Equal(0x20u, key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("é")]
    public void TryParse_RejectsUnknownKeys(string key) =>
        Assert.False(HotkeyChord.TryParse(new HotkeyConfig { Key = key }, out _, out _));

    [Theory]
    [InlineData("A", false)]
    [InlineData("A", false, "Shift")]
    [InlineData("A", true, "Ctrl")]
    [InlineData("F9", true)]
    public void IsSafeGlobalHotkey(string key, bool expected, params string[] modifiers) =>
        Assert.Equal(expected, HotkeyChord.IsSafeGlobalHotkey(new HotkeyConfig { Key = key, Modifiers = [.. modifiers] }));

    [Fact]
    public void Format_NormalizesNames() =>
        Assert.Equal(
            "Ctrl + Win + S",
            HotkeyChord.Format(new HotkeyConfig { Modifiers = ["control", "cmd", "ctrl"], Key = "S" }));
}
