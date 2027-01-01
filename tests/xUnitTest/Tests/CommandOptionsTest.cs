// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Command;
using Xunit;

namespace XunitTest;

// The command line's one option table and reader (KimiOptions.Read; IMPL 20.3, 20.3.2, 20.5, 20.6.2; the owner's O-525, O-526 and
// O-527; PLAN G1236, G1237), on a line's words (TataraCommand.Words), which its command receives unchanged.
public class CommandOptionsTest
{
    // A row: the command, its line, the values read ("name=value,value;...": each occurrence's, in the table's spelling), the inputs
    // and the invalid options' texts ("|" between two). Names ignore case (O-525); test reads the one table (G1236); the listed values
    // ignore case, a Boolean is read as bool.TryParse reads it and a listed text is not trimmed (O-525, the Middle's D1); --locked and
    // --no-build alone mean true (O-525); a value is never an option word, so a removed name after --filter leaves it without its
    // value; a removed option is invalid with any value and every other invalid option is reported where it is read; a repeated option
    // is invalid in any spelling (O-526 Q3), and each occurrence's value that reads is kept (PLAN G1715); each command takes its rows
    // (IMPL 20.3, 20.5, 20.6.2; restore's --Target, O-527); a word of dashes alone is an input, and an option after it is read (O-526
    // Q2); the inputs follow the command's synopsis (IMPL 20.3; R9-M20): a placeholder takes any, tatara and csp none, toolchain the
    // word verify, compared exactly, and each other input or a missing word is its own error; on kimi's own line (the empty command,
    // which has no row) the first word, when it is an input, is an unknown command after the invalid options, and an option word or an
    // ill-formed word there is only its invalid option (IMPL 20.3; PLAN G1703).
    [Theory]
    [InlineData("check", "T --format json", "--Format=json", "T", "")]
    [InlineData("check", "T --FORMAT JSON", "--Format=json", "T", "")]
    [InlineData("test", "T --format json --list", "--Format=json;--list=true", "T", "")]
    [InlineData("test", "T --Formats json --list", "--list=true", "T json", "Unknown option: --Formats")]
    [InlineData("test", "T --target w --Debug TRUE --list", "--Target=w;--Debug=true;--list=true", "T", "")]
    [InlineData("test", "T --Targets w", "", "T w", "Unknown option: --Targets")]
    [InlineData("check", "T --Debug \" true\"", "--Debug=true", "T", "")]
    [InlineData("check", "--locked \" false\"", "--locked=false", "", "")]
    [InlineData("check", "T --Format \" json\"", "", "T", "Invalid value: --Format  json")]
    [InlineData("check", "T --Format yaml", "", "T", "Invalid value: --Format yaml")]
    [InlineData("check", "T --Debug yes", "", "T", "Invalid value: --Debug yes")]
    [InlineData("check", "T --Debug", "", "T", "Missing value: --Debug")]
    [InlineData("run", "T --no-build", "--no-build=true", "T", "")]
    [InlineData("check", "--locked T", "--locked=true", "T", "")]
    [InlineData("check", "T --locked FALSE", "--locked=false", "T", "")]
    [InlineData("build", "--locked --Target \"a target\" --Debug true --Manifest \"folder with spaces/app.link.json\"", "--locked=true;--Target=a target;--Debug=true;--Manifest=folder with spaces/app.link.json", "", "")]
    [InlineData("test", "T --filter passes --list", "--filter=passes;--list=true", "T", "")]
    [InlineData("test", "T --list true", "--list=true", "T true", "")]
    [InlineData("test", "T --filter --LlvmBin --list", "--list=true", "T", "Missing value: --filter|--LlvmBin was removed: Kimi carries its toolchain.")]
    [InlineData("check", "T --Target --LlvmBin", "", "T", "Missing value: --Target|--LlvmBin was removed: Kimi carries its toolchain.")]
    [InlineData("check", "T --LlvmBin a --LlvmBin b", "", "T a b", "--LlvmBin was removed: Kimi carries its toolchain.|--LlvmBin was removed: Kimi carries its toolchain.")]
    [InlineData("check", "T --bogus --Target=x", "", "T", "Unknown option: --bogus|Unknown option: --Target=x")]
    [InlineData("check", "T --Debug true --debug false", "--Debug=true,false", "T", "Repeated option: --Debug")]
    [InlineData("check", "T --Debug yes --debug true", "--Debug=true", "T", "Invalid value: --Debug yes|Repeated option: --Debug")]
    [InlineData("check", "T --Debug true --debug yes", "--Debug=true", "T", "Repeated option: --Debug|Invalid value: --Debug yes")]
    [InlineData("check", "T --Debug --Debug", "", "T", "Missing value: --Debug|Repeated option: --Debug|Missing value: --Debug")]
    [InlineData("test", "T --Format json --Format text", "--Format=json,text", "T", "Repeated option: --Format")]
    [InlineData("test", "T --jobs 2 --jobs x", "--jobs=2,x", "T", "Repeated option: --jobs")]
    [InlineData("restore", "T --Target w", "--Target=w", "T", "")]
    [InlineData("build", "T --Format json", "", "T json", "Unknown option: --Format")]
    [InlineData("restore", "T --Debug true --locked", "", "T true", "Unknown option: --Debug|Unknown option: --locked")]
    [InlineData("toolchain", "verify --Report r", "--Report=r", "verify", "")]
    [InlineData("tatara", "--no-build", "", "", "Unknown option: --no-build")]
    [InlineData("run", "T -- x", "", "T -- x", "")]
    [InlineData("run", "T -- --no-build", "--no-build=true", "T --", "")]
    [InlineData("run", "T --Native app.link.json", "", "T app.link.json", "Unknown option: --Native")]
    [InlineData("tatara", "help", "", "help", "Unexpected input: help. Use kimi help tatara.")]
    [InlineData("toolchain", "--Report r", "--Report=r", "", "Missing input: verify. Use kimi help toolchain.")]
    [InlineData("toolchain", "verify extra", "", "verify extra", "Unexpected input: extra. Use kimi help toolchain.")]
    [InlineData("csp", "a b", "", "a b", "Unexpected input: a. Use kimi help csp.|Unexpected input: b. Use kimi help csp.")]
    [InlineData("toolchain", "Verify", "", "Verify", "Unexpected input: Verify. Use kimi help toolchain.")]
    [InlineData("csp", "", "", "", "")]
    [InlineData("", "bulid --Target x", "", "bulid x", "Unknown option: --Target|Unknown command 'bulid'. Use kimi help to list the commands.")]
    [InlineData("", "-- --Debug true", "", "-- true", "Unknown option: --Debug|Unknown command '--'. Use kimi help to list the commands.")]
    [InlineData("", "bulid x", "", "bulid x", "Unknown command 'bulid'. Use kimi help to list the commands.")]
    [InlineData("", "--Target x", "", "x", "Unknown option: --Target")]
    [InlineData("", "<D800> --Target x", "", "x", "Invalid argument 1: not well-formed UTF-16|Unknown option: --Target")]
    [InlineData("test", "T --filter A<D800> --Format json --list", "--Format=json;--list=true", "T", "Invalid argument 3: not well-formed UTF-16")]
    [InlineData("check", "T --x<D800>", "", "T", "Invalid argument 2: not well-formed UTF-16")]
    [InlineData("check", "P<D800>.kimiproj --Format json", "--Format=json", "", "Invalid argument 1: not well-formed UTF-16")]
    [InlineData("check", "T --Format yaml --Target x<D800>", "", "T", "Invalid value: --Format yaml|Invalid argument 5: not well-formed UTF-16")]
    public void AnArgumentIsReadByTheTable(string command, string line, string values, string inputs, string errors)
    {
        // <D800> is a lone surrogate (G1624, O-593 (a); IMPL 20.3): a word that is not well-formed UTF-16, wherever it is read, is an
        // invalid option named by its position among the command's words, never interpreted or echoed; every other word is read as before.
        var read = KimiOptions.Read(command, TataraCommand.Words(line.Replace("<D800>", "\uD800", StringComparison.Ordinal)), out var words, out var invalid);
        Assert.Equal(values, string.Join(';', read.Select(x => x.Key + "=" + string.Join(',', x))));
        Assert.Equal(inputs, string.Join(' ', words));
        Assert.Equal(errors, string.Join('|', invalid));
    }

    // An option and a removed option are named by one rule (T-M15's Reading, now the reader's own): an option word, after its leading
    // dashes, equals the row's name ignoring case (O-525, O-526 Q1). A quoted word arrives unwrapped, as a line's words hand it on; a
    // word without a dash is an input, and --Target=x names no row.
    [Theory]
    [InlineData("--Target", true)]
    [InlineData("-Target", true)]
    [InlineData("--TARGET", true)]
    [InlineData("---target", true)]
    [InlineData("\"--Target\"", true)]
    [InlineData("Target", false)]
    [InlineData("--Target=x", false)]
    public void ARemovedOptionIsNamedAsTheReaderBindsAnOption(string spelling, bool binds)
    {
        var values = KimiOptions.Read(CheckCommand.Name, TataraCommand.Words(spelling + " value"), out _, out _);
        Assert.Equal(binds, values["--Target"].FirstOrDefault() == "value");
        var removed = spelling.Replace("Target", "LlvmBin", StringComparison.OrdinalIgnoreCase);
        _ = KimiOptions.Read(CheckCommand.Name, TataraCommand.Words(removed + " value"), out _, out var errors);
        Assert.Equal(binds, errors.Contains("--LlvmBin was removed: Kimi carries its toolchain."));
    }

    // The compiler options among a command's values (KimiOptions.From): each row's property, its default where it is absent.
    [Fact]
    public void TheCompilerOptionsAreTheValuesRead()
    {
        var options = KimiOptions.From(KimiOptions.Read(RunCommand.Name, ["--no-build", "--locked", "--Target", "folder with spaces", "--Debug", "true"], out _, out _));
        Assert.Equal((true, true, true, "folder with spaces", "text", null), (options.NoBuild, options.Locked, options.Debug, options.Target, options.Format, options.Manifest));
        options = KimiOptions.From(KimiOptions.Read(BuildCommand.Name, ["--Manifest", "app.link.json"], out _, out _));
        Assert.Equal((false, false, false, string.Empty, "app.link.json"), (options.NoBuild, options.Locked, options.Debug, options.Target, options.Manifest));
        options = KimiOptions.From(KimiOptions.Read(BuildCommand.Name, ["--Native", "app.link.json", "app.kimiproj"], out _, out _));
        Assert.Equal("app.link.json", options.Native);
    }

    // The usage text is the tables' (KimiOptions.Usage; R9-M20): the command's synopsis (IMPL 20.3), then each option row naming it, in
    // the table's order, with its value form: a listed value's values, IMPL's spelling of a value, <value> where IMPL spells none.
    [Theory]
    [InlineData("build", "kimi build <input>\n  --Target <value>\n  --Debug true|false\n  --locked [true|false]\n  --Manifest <file>\n  --Native <Name.link.json>")]
    [InlineData("check", "kimi check <input>\n  --Target <value>\n  --Debug true|false\n  --locked [true|false]\n  --Format text|json")]
    [InlineData("toolchain", "kimi toolchain verify\n  --Report <path>")]
    [InlineData("csp", "kimi csp\n  --Mcp")]
    [InlineData("restore", "kimi restore <project>\n  --Target <value>")]
    [InlineData("emit", "kimi emit <input>\n  --Target <value>\n  --Debug true|false\n  --locked [true|false]")]
    [InlineData("run", "kimi run <input>\n  --Target <value>\n  --Debug true|false\n  --locked [true|false]\n  --no-build [true|false]")]
    [InlineData("tatara", "kimi tatara")]
    [InlineData("test", "kimi test <input>\n  --Target <value>\n  --Debug true|false\n  --locked [true|false]\n  --Format text|json\n  --list\n  --allow-empty\n  --no-parallel\n  --filter TEXT\n  --case ID\n  --jobs N\n  --timeout DURATION\n  --recovery-grace <value>\n  --results-dir <value>\n  --case-diagnostic-count <value>\n  --case-diagnostic-bytes <value>\n  --case-log-bytes <value>\n  --run-diagnostic-count <value>\n  --run-diagnostic-bytes <value>\n  --run-log-bytes <value>")]
    public void TheUsageIsTheTables(string command, string usage) => Assert.Equal(usage, KimiOptions.Usage(command).ReplaceLineEndings("\n"));

    // Every command's usage, for the empty name (a help request naming no command): each Commands row's, in IMPL 20.3's order, one
    // empty line between two; a removed option and the default command have none.
    [Fact]
    public void TheUsageOfEveryCommandIsEachRows()
    {
        var all = KimiOptions.Usage(string.Empty);
        Assert.Equal(string.Join(Environment.NewLine + Environment.NewLine, KimiOptions.Commands.Select(x => KimiOptions.Usage(x.Name))), all);
        Assert.DoesNotContain("--ToolchainRoot", all, StringComparison.Ordinal);
        Assert.DoesNotContain("--LlvmBin", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Default", all, StringComparison.Ordinal);
    }

    // The Commands rows are in IMPL 20.3's order (its table's commands that Kimi registers): the usage of every command follows it.
    [Fact]
    public void TheCommandsAreInTheOrderOfImpl()
    {
        Assert.Equal(["restore", "check", "emit", "build", "run", "tatara", "test", "toolchain", "csp"], KimiOptions.Commands.Select(x => x.Name));
    }

    // Each Commands row creates its own command (CommandUnit.Product.Execute runs it on the words after the row's name; no other list
    // names the commands): on a unit built as the CLI builds it, the created command is the class whose Name the row holds.
    [Fact]
    public void EachCommandsRowCreatesItsCommand()
    {
        var provider = TataraCommandTest.Unit(new TataraCommandTest.SessionConsole()).Context.ServiceProvider;
        Assert.All(KimiOptions.Commands, x => Assert.Equal(x.Name, x.Create(provider).GetType().GetField("Name")?.GetValue(null)));
    }
}
