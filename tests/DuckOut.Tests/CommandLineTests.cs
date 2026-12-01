using DuckOut.Cli;

namespace DuckOut.Tests;

public class CommandLineTests
{
    [Fact]
    public void NoArguments_RunsTray()
    {
        var o = CommandLine.Parse([]);
        Assert.Equal(RunMode.Tray, o.Mode);
        Assert.Null(o.Error);
    }

    [Fact]
    public void Dump_WithAllOptions()
    {
        var o = CommandLine.Parse(["--dump", "--label", "mic-off_cam-on", "--out", @"C:\dumps", "--all", "--max-nodes", "1000", "--process", "ms-teams.exe"]);
        Assert.Equal(RunMode.Dump, o.Mode);
        Assert.Equal("mic-off_cam-on", o.Label);
        Assert.Equal(@"C:\dumps", o.OutputDirectory);
        Assert.True(o.AllWindows);
        Assert.Equal(1000, o.MaxNodes);
        Assert.Equal("ms-teams", o.ProcessName);
        Assert.Null(o.Error);
    }

    [Fact]
    public void OptionsAreCaseInsensitive_AndOrderFree()
    {
        var o = CommandLine.Parse(["--LABEL", "x", "--Dump"]);
        Assert.Equal(RunMode.Dump, o.Mode);
        Assert.Equal("x", o.Label);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("/?")]
    public void Help(string arg)
    {
        var o = CommandLine.Parse([arg]);
        Assert.Equal(RunMode.Help, o.Mode);
        Assert.Null(o.Error);
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--dump", "--label")]
    [InlineData("--dump", "--label", "--all")]
    [InlineData("--dump", "--max-nodes", "ten")]
    [InlineData("--dump", "--max-nodes", "5")]
    [InlineData("--dump", "--process")]
    [InlineData("--label", "x")]
    public void BadArguments_ShowHelpWithError(params string[] args)
    {
        var o = CommandLine.Parse(args);
        Assert.Equal(RunMode.Help, o.Mode);
        Assert.False(string.IsNullOrEmpty(o.Error));
    }
}
