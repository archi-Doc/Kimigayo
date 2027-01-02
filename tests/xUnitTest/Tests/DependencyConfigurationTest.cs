// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class DependencyConfigurationTest
{
    private const string LlvmBinRemoved = "LlvmBin was removed: Kimi carries its toolchain. Remove the LlvmBin setting.";
    private const string KotonohaArrayRemoved = "KotonohaArray is no longer supported. Replace it with Dependencies using PackageId, PackageVersion and a Project or Package source.";
    private const string OutputKindNote = "OutputKind must be Application or Library.";
    private const string OptimizationNote = "Optimization must be O0 or O2.";
    private const string OutputPathNote = "OutputPath must be a .ll path without linker options.";
    private const string TargetsNote = "Targets requires nonempty, non-blank target names.";
    private const string SupplyNote = "NativeLibraries requires nonempty logical names; ContractId must be nonempty and Sha256 must be 64 hexadecimal digits when present.";
    private const string RequirementNote = "NativeRequirements entry 'codec' requires Kind \"static\" or \"import\"; ContractId must be nonempty and Sha256 must be 64 hexadecimal digits when present.";
    private const string IdentityNote = "Dependency 'b' requires a valid PackageId and exact PackageVersion.";

    [Theory]
    [InlineData("PackageId=\"Example.math\" PackageVersion=\"1\"")]
    [InlineData("PackageId=\"example..math\" PackageVersion=\"1\"")]
    [InlineData("PackageId=\"example.math\"")]
    [InlineData("PackageId=\"example.math\" PackageVersion=\"*\"")]
    [InlineData("Dependencies={Math={PackageId=\"example.math\" PackageVersion=\"1\" Project=\"M.kimiproj\" Package=\"M.kimipkg\"}}")]
    [InlineData("Dependencies={Kimi={PackageId=\"example.core\" PackageVersion=\"1\"}}")]
    [InlineData("Dependencies={Math={PackageId=\"example.math\" PackageVersion=\"1\"} Math={PackageId=\"example.math\" PackageVersion=\"2\"}}")]
    [InlineData("PackageId=\"a-\" PackageVersion=\"1\"")]
    [InlineData("PackageId=\"1a\" PackageVersion=\"1\"")]
    [InlineData("PackageId=\"a\" PackageVersion=\"v 1\"")]
    [InlineData("Dependencies={\"not-a-name\"={PackageId=\"a\" PackageVersion=\"1\"}}")]
    [InlineData("Dependencies={\"e\\u0301\"={PackageId=\"a\" PackageVersion=\"1\"}}")]
    [InlineData("Dependencies={Math={PackageId=\"a\" PackageVersion=\"1\" Project=\"M.kimi\"}}")]
    [InlineData("Dependencies={Math={PackageId=\"a\" PackageVersion=\"1\" Package=\"\"}}")]
    [InlineData("Dependencies={Math={PackageId=\"a\" PackageVersion=\"1\"}} Dependencies={\"Ma\\u0074h\"={PackageId=\"a\" PackageVersion=\"2\"}}")]
    [InlineData("TestDependencies={Math={PackageId=\"a\" PackageVersion=\"1\"} Math={PackageId=\"a\" PackageVersion=\"2\"}}")]
    [InlineData("PackageSources={{Store=\"packages\" PackageId=\"a\"}}")]
    [InlineData("PackageSources={{PackageId=\"a\" PackageVersion=\"1\"}}")]
    [InlineData("TestSources={\"tests/*.kimi\"}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={ContractId=\"c\"}}}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"dynamic\"}}}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\" ContractId=\"\"}}}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\" Sha256=\"abc\"}}}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\" Sha256=\"gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg\"}}}")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={codec={Input=\"codec.lib\"}}}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\"}}} NativeLibraries={\"x86_64-pc-windows-msvc\"={codec={Kind=\"import\" Input=\"codec.lib\"}}}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\" ContractId=\"a\"}}} NativeLibraries={\"x86_64-pc-windows-msvc\"={codec={ContractId=\"b\" Input=\"codec.lib\"}}}")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={kernel32={Kind=\"import\" Input=\"kernel32.lib\"}}}")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={unused={Kind=\"unknown\" Input=\"unused.lib\"}}}")]
    [InlineData("NativeRequirements={t={codec={Kind=\"static\"} codec={Kind=\"import\"}}}")]
    [InlineData("NativeRequirements={t={codec={Kind=\"static\"}} t={codec={Kind=\"import\"}}}")]
    [InlineData("NativeRequirements={t={codec={Kind=\"static\"}}} NativeRequirements={t={codec={Kind=\"import\"}}}")]
    [InlineData("NativeLibraries={t={codec={Kind=\"static\" Input=\"a.lib\"} codec={Kind=\"static\" Input=\"b.lib\"}}}")]
    [InlineData("NativeLibraries={t={codec={Kind=\"static\" Input=\"a.lib\"}} t={observer={Kind=\"static\" Input=\"b.lib\"}}}")]
    [InlineData("NativeLibraries={t={codec={Kind=\"static\" Input=\"a.lib\"}}} NativeLibraries={t={{Name=\"observer\" Kind=\"static\" Input=\"b.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Name=\"codec\" Kind=\"static\" Input=\"a.lib\"} {Name=\"codec\" Kind=\"static\" Input=\"b.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Kind=\"static\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Name=\"codec\" Kind=\"static\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"Example..codec\" PackageVersion=\"1\"} Name=\"codec\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\"} Name=\"codec\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Name=\"codec\" ContractId=\"\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Name=\"kernel32\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={codec={Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={codec={Name=\"other\" Kind=\"static\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={\"x\"}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"codec\" ContractId=\"a\" Input=\"a.lib\"} {Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"codec\" ContractId=\"b\" Input=\"b.lib\"}}}")]
    [InlineData("NativeRequirements={t={{Kind=\"static\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Name=\"kimi_backend\" Input=\"a.lib\"}}}")]
    [InlineData("NativeLibraries={t={codec={Kind=\"static\" Input=\"a.lib\"}}} NativeLibraries={u={codec={Kind=\"static\" Input=\"b.lib\"}}}")]
    [InlineData("NativeRequirements={t={codec={Kind=\"static\"}}} NativeRequirements={u={codec={Kind=\"static\"}}}")]
    [InlineData("Dependencies={Math={PackageId=\"a\" PackageVersion=\"1\"}} Dependencies={Geometry={PackageId=\"b\" PackageVersion=\"1\"}}")]
    [InlineData("TestDependencies={Math={PackageId=\"a\" PackageVersion=\"1\"}} TestDependencies={Geometry={PackageId=\"b\" PackageVersion=\"1\"}}")]
    [InlineData("CompileTimeSettings={A={Bool=true}} CompileTimeSettings={B={Bool=true}}")]
    public void InvalidDependencyDeclarationsCannotBeSilentlyLoaded(string source)
        => Assert.Throws<ProjectConfigurationException>(() => ProjectFile.Load(Encoding.UTF8.GetBytes(source)));

    // IMPL 20.4 (Tatara B6a and G1211, decision 20; B7b5, R2): kernel32, kimi_backend and c, every target row's supplies, are the
    // compiler's, so a project's entry for any of them, a requirement or a supply, its own or for a package, under any target key, fails at
    // the load with one note naming it and its record, each entry its own (SPEC 23.1.2; NativeConfiguration; publication does not repeat
    // the check, DECISIONS R5-M165). Each expected entry is "<record>.<name>".
    [Theory]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={kernel32={Kind=\"import\" Input=\"sdk/kernel32.lib\"}}}", "NativeLibraries.kernel32")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={kimi_backend={Kind=\"static\" Input=\"vendor/kimi_backend.lib\"}}}", "NativeLibraries.kimi_backend")]
    [InlineData("NativeLibraries={\"x86_64-unknown-linux-gnu\"={kimi_backend={Kind=\"static\" Input=\"a.lib\"}}}", "NativeLibraries.kimi_backend")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Name=\"kimi_backend\" Input=\"a.lib\"}}}", "NativeLibraries.kimi_backend")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={kernel32={Kind=\"import\"}}}", "NativeRequirements.kernel32")]
    [InlineData("NativeRequirements={\"x86_64-unknown-linux-gnu\"={kimi_backend={Kind=\"static\"}}}", "NativeRequirements.kimi_backend")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={kimi_backend={Kind=\"static\"} kernel32={Kind=\"import\"}}}", "NativeRequirements.kimi_backend", "NativeRequirements.kernel32")]
    [InlineData("NativeRequirements={t={kernel32={Kind=\"import\"}}} NativeLibraries={t={kernel32={Input=\"k.lib\"}}}", "NativeRequirements.kernel32", "NativeLibraries.kernel32")]
    [InlineData("NativeRequirements={t={kimi_backend={Kind=\"static\"}}} NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Name=\"kimi_backend\" Input=\"a.lib\"}}}", "NativeRequirements.kimi_backend", "NativeLibraries.kimi_backend")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={c={Kind=\"static\" Input=\"c.lib\"}}}", "NativeLibraries.c")]
    [InlineData("NativeLibraries={\"x86_64-unknown-linux-musl\"={c={Kind=\"static\" Input=\"c.a\"}}}", "NativeLibraries.c")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Name=\"c\" Input=\"c.a\"}}}", "NativeLibraries.c")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={c={Kind=\"static\"}}}", "NativeRequirements.c")]
    [InlineData("NativeRequirements={\"x86_64-unknown-linux-musl\"={c={Kind=\"static\"}}}", "NativeRequirements.c")]
    [InlineData("NativeRequirements={t={c={Kind=\"static\"}}} NativeLibraries={t={c={Input=\"c.a\"}}}", "NativeRequirements.c", "NativeLibraries.c")]
    public void AReservedSupplysEntryFailsAtTheLoad(string source, params string[] entries)
    {
        var failures = Assert.Throws<ProjectConfigurationException>(() => ProjectFile.Load(Encoding.UTF8.GetBytes(source))).Failures;
        var expected = entries.Select(static x => x.Split('.')).Select(static x => $"{x[1]} is supplied by the compiler. Remove the {x[1]} entry from {x[0]}.");
        Assert.Equal(expected.Order(StringComparer.Ordinal), failures.Order(StringComparer.Ordinal));
    }

    // IMPL 20.2 (PLAN G1253): a name that is no setting, a removed one included (Tatara B6b5, decision 20), fails the load with its note
    // at each occurrence, whatever its value, which is never read; it is never a repeated setting, and every other element is still
    // walked (SPEC 23.1.2: they are independent). Names compare ordinally. A Test field the same, named by its path (PLAN G1716: tf10
    // was "Unknown or duplicate Test setting: Foo" twice). KotonohaArray is no IMPL 20.2 setting: a removed name whose note names its
    // replacement, with any value (n5 empty, n6 a valid element, a5 an ill-typed one). Fail-before: n1-n3 and n5 loaded; n4 was
    // "Duplicate Foo setting." alone; n6 had the two notes in the other order; a5 also had an ill-typed element's note.
    [Theory]
    [InlineData("NativeBindings={}", new[] { NativeConfiguration.SupersededBindings })]
    [InlineData("NativeBindings={\"x86_64-pc-windows-msvc\"={codec=\"codec.lib\"}}", new[] { NativeConfiguration.SupersededBindings })]
    [InlineData("LlvmBin=\"C:/llvm/bin\"", new[] { LlvmBinRemoved })]
    [InlineData("LlvmBin=null", new[] { LlvmBinRemoved })]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\"} LlvmBin=\"C:/llvm/bin\" NativeBindings={}", new[] { LlvmBinRemoved, NativeConfiguration.SupersededBindings })]
    [InlineData("Foo=1", new[] { "Unknown setting: Foo" })]
    [InlineData("Targets={\"t\"} Foo=1 Bar={a=1}", new[] { "Unknown setting: Foo", "Unknown setting: Bar" })]
    [InlineData("targets={\"t\"}", new[] { "Unknown setting: targets" })]
    [InlineData("Foo=1 Foo=2", new[] { "Unknown setting: Foo", "Unknown setting: Foo" })]
    [InlineData("Test={Foo=1 Foo=2}", new[] { "Unknown setting: Test.Foo", "Unknown setting: Test.Foo" })]
    [InlineData("KotonohaArray={}", new[] { KotonohaArrayRemoved })]
    [InlineData("KotonohaArray={{Name=\"Math\" Version=\"1\"}} LlvmBin=\"x\"", new[] { KotonohaArrayRemoved, LlvmBinRemoved })]
    [InlineData("KotonohaArray={5 {Name=\"Math\" Version=\"1\"}}", new[] { KotonohaArrayRemoved })]
    public void ANameThatIsNotASettingFailsTheLoad(string source, string[] notes)
    {
        Assert.Equal(notes, Assert.Throws<ProjectConfigurationException>(() => ProjectFile.Load(Encoding.UTF8.GetBytes(source))).Failures);
    }

    // IMPL 20.1 (PLAN G1010, R9 part B's Revision 2): a key that is not a name, at each position the map checks read, is the
    // configuration's failure with its own note naming its map (SPEC 23.1.2), never a reader exception; the failed element then reads
    // as absent (a top-level setting as its default, a map's entry as left out), so no read of it fails after it (PLAN G1363, G1606).
    [Theory]
    [InlineData("2=\"a\"", "the project file")]
    [InlineData("Dependencies={1={}}", "Dependencies")]
    [InlineData("Test={1=2}", "Test")]
    [InlineData("Test={Environment={1=\"a\"}}", "Test.Environment")]
    [InlineData("NativeLibraries={1=2}", "NativeLibraries")]
    [InlineData("NativeRequirements={1=2}", "NativeRequirements")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={1=2}}", "NativeLibraries")]
    public void ASettingNameThatIsNotANameFailsTheLoad(string source, string map)
    {
        Assert.Equal(
            new[] { $"A setting name in {map} must be a name." },
            Assert.Throws<ProjectConfigurationException>(() => ProjectFile.Load(Encoding.UTF8.GetBytes(source))).Failures);
    }

    // IMPL 20.2 (PLAN G1363, G1365): an ill-typed value, a map position whose value is not a map, OutputKind's rule and the
    // NativeLibraries record rules are the configuration's failures, each its own note naming its setting or position (SPEC 23.1.2),
    // never a reader exception. A failed setting reads as its default, so the configuration's rules still report (t11, t12). A settings
    // map's entries, an array's elements and a target's records are read alone (PLAN G1606, G1642): a failed entry, target or self record
    // is left out at every occurrence of its name, a failed element alone, and its siblings' rules still report. Test is a node of its
    // fields and Test.Environment of its entries, each read alone (PLAN G1716: tf1-tf9; before it a note inside Test hid every other
    // field's, and Test's ill-typed fields gave one "Test has an ill-typed value."). A nil entry, element or Test.Environment value is
    // an ill-typed value of its position and a nil target a target that is not a map, one note each at the load (IMPL 20.2, PLAN G1644).
    // A repeated setting is its own note at its key, and its value is read as a first occurrence's (PLAN G1643, IMPL 20.2). The rows are the R9 probes' (c, g, t), the review's (m: one per map
    // position; r: the moved record rules) and G1606's (from the first Dependencies row); a shorthand record's rules are ValidateSupply's.
    [Theory]
    [InlineData("OutputKind={}", OutputKindNote)]
    [InlineData("OutputKind=\"Foo\"", OutputKindNote)]
    [InlineData("OutputKind=5", OutputKindNote)]
    [InlineData("Test={DiagnosticCount=\"x\"}", "Test.DiagnosticCount has an ill-typed value.")]
    [InlineData("Test={DiagnosticCount=99999999999}", "Test.DiagnosticCount has an ill-typed value.")]
    [InlineData("Targets=5", "Targets has an ill-typed value.")]
    [InlineData("Optimization={a=1}", "Optimization has an ill-typed value.")]
    [InlineData("2=\"a\" Dependencies=5", "A setting name in the project file must be a name.", "Dependencies must be a map.")]
    [InlineData("LlvmBin=\"x\" Dependencies=5", LlvmBinRemoved, "Dependencies must be a map.")]
    [InlineData("PackageId=5", "PackageId has an ill-typed value.")]
    [InlineData("Foo=1 PackageId=5", "Unknown setting: Foo", "PackageId has an ill-typed value.")]
    [InlineData("Optimization={a=1} Test={DiagnosticCount=\"x\"}", "Optimization has an ill-typed value.", "Test.DiagnosticCount has an ill-typed value.")]
    [InlineData("LlvmBin=\"x\" Optimization={a=1}", LlvmBinRemoved, "Optimization has an ill-typed value.")]
    [InlineData("Test=5", "Test must be a map.")]
    [InlineData("NativeLibraries={t={codec={Name=\"other\" Kind=\"static\" Input=\"a.lib\"}}}", SupplyNote)]
    [InlineData("Dependencies=5 Test=5", "Dependencies must be a map.", "Test must be a map.")]
    [InlineData("Dependencies=5", "Dependencies must be a map.")]
    [InlineData("OutputKind=\"Foo\" Test={DiagnosticCount=\"x\"}", OutputKindNote, "Test.DiagnosticCount has an ill-typed value.")]
    [InlineData("PackageId=5 PackageVersion=\"1.0.0\"", "PackageId has an ill-typed value.", "PackageId and PackageVersion must both be supplied with valid exact identity spellings.")]
    [InlineData("Optimization={a=1} Alias={\" \"}", "Optimization has an ill-typed value.", "Alias requires nonempty Container paths.")]
    [InlineData("NativeLibraries=5", "NativeLibraries must be a map.")]
    [InlineData("NativeRequirements=5", "NativeRequirements must be a map.")]
    [InlineData("NativeRequirements={t=5}", "NativeRequirements target 't' must be a map.")]
    [InlineData("NativeLibraries={t=5}", "NativeLibraries target 't' must be a map.")]
    [InlineData("NativeRequirements={t={{Kind=\"static\"}}}", "NativeRequirements target 't' must be a map.")]
    [InlineData("Test={Environment=5}", "Test.Environment must be a map.")]
    [InlineData("CompileTimeSettings=5", "CompileTimeSettings must be a map.")]
    [InlineData("TestDependencies=5", "TestDependencies must be a map.")]
    [InlineData("NativeLibraries={t={{Name=\"codec\" Kind=\"static\" Input=\"a.lib\"} {Name=\"codec\" Kind=\"static\" Input=\"b.lib\"}}}", "Duplicate native entry: t/codec")]
    [InlineData("NativeLibraries={t={{Kind=\"static\" Input=\"a.lib\"}}}", "A self-targeted NativeLibraries record requires a Name.")]
    [InlineData("NativeLibraries={t={\"x\"}}", "NativeLibraries target 't' record 1 has an ill-typed value.")]
    [InlineData("NativeLibraries={t={null}}", "NativeLibraries target 't' record 1 has an ill-typed value.")]
    [InlineData("NativeLibraries={t={codec=5}}", "NativeLibraries target 't' entry 'codec' has an ill-typed value.")]
    [InlineData("NativeLibraries={t={codec={Package={PackageId=\"example.codec\" PackageVersion=\"1\"} Kind=\"static\" Input=\"a.lib\"}}}", SupplyNote)]
    [InlineData("NativeLibraries={t={codec=null}}", "NativeLibraries target 't' entry 'codec' has an ill-typed value.")]
    [InlineData("NativeRequirements={t={codec=null}}", "NativeRequirements target 't' entry 'codec' has an ill-typed value.")]
    [InlineData("Dependencies={a=5 b={PackageId=\"Bad\" PackageVersion=\"1\"}}", "Dependencies entry 'a' has an ill-typed value.", IdentityNote)]
    [InlineData("Dependencies={a=5 b=5}", "Dependencies entry 'a' has an ill-typed value.", "Dependencies entry 'b' has an ill-typed value.")]
    [InlineData("Dependencies={2=\"x\" b={PackageId=\"Bad\" PackageVersion=\"1\"}}", "A setting name in Dependencies must be a name.", IdentityNote)]
    [InlineData("CompileTimeSettings={x=5}", "CompileTimeSettings entry 'x' has an ill-typed value.")]
    [InlineData("NativeRequirements={t=5 u={codec={Kind=\"bad\"}}}", "NativeRequirements target 't' must be a map.", RequirementNote)]
    [InlineData("NativeRequirements={t=5 u=null}", "NativeRequirements target 't' must be a map.", "NativeRequirements target 'u' must be a map.")]
    [InlineData("NativeRequirements={t={a=5 codec={Kind=\"bad\"}}}", "NativeRequirements target 't' entry 'a' has an ill-typed value.", RequirementNote)]
    [InlineData("TestDependencies={a=5 b={PackageId=\"Bad\" PackageVersion=\"1\"}}", "TestDependencies entry 'a' has an ill-typed value.")]
    [InlineData("Dependencies={a={PackageId=\"a\" PackageVersion=\"1\"} a={PackageId=\"a\" PackageVersion=\"2\"} b={PackageId=\"Bad\" PackageVersion=\"1\"}}", "Duplicate dependency reference name: a", IdentityNote)]
    [InlineData("Dependencies={a={PackageId=\"Bad\" PackageVersion=\"1\"} a={PackageId=\"Bad\" PackageVersion=\"2\"} b={PackageId=\"Bad\" PackageVersion=\"1\"}}", "Duplicate dependency reference name: a", IdentityNote)]
    [InlineData("NativeRequirements={t={codec={Kind=\"static\"}} t={x={Kind=\"static\"}} u={codec={Kind=\"bad\"}}}", "Duplicate native target: t", RequirementNote)]
    [InlineData("NativeRequirements={t={codec={Kind=\"bad\"}} t={codec={Kind=\"bad\"}} u={codec={Kind=\"bad\"}}}", "Duplicate native target: t", RequirementNote)]
    [InlineData("NativeRequirements={t={1=2 codec={Kind=\"bad\"}}}", "A setting name in NativeRequirements must be a name.", RequirementNote)]
    [InlineData("NativeLibraries={t={a=5 codec={Name=\"other\" Kind=\"static\" Input=\"a.lib\"}}}", "NativeLibraries target 't' entry 'a' has an ill-typed value.", SupplyNote)]
    [InlineData("NativeLibraries={t={{Kind=\"static\" Input=\"a.lib\"}} u={codec={Name=\"other\" Kind=\"static\" Input=\"b.lib\"}}}", "A self-targeted NativeLibraries record requires a Name.", SupplyNote)]
    [InlineData("NativeRequirements={t=null}", "NativeRequirements target 't' must be a map.")]
    [InlineData("NativeLibraries={t=null}", "NativeLibraries target 't' must be a map.")]
    [InlineData("Dependencies={a=null b={PackageId=\"Bad\" PackageVersion=\"1\"}}", "Dependencies entry 'a' has an ill-typed value.", IdentityNote)]
    [InlineData("TestDependencies={a=null}", "TestDependencies entry 'a' has an ill-typed value.")]
    [InlineData("CompileTimeSettings={x=null}", "CompileTimeSettings entry 'x' has an ill-typed value.")]
    [InlineData("Alias={null \" \"}", "Alias element 1 has an ill-typed value.", "Alias requires nonempty Container paths.")]
    [InlineData("PackageSources={null}", "PackageSources element 1 has an ill-typed value.")]
    [InlineData("Test={Environment={X=null}}", "Test.Environment entry 'X' has an ill-typed value.")]
    [InlineData("NativeRequirements={t={codec={Kind=\"static\"} x=5}} NativeLibraries={t={codec={Input=\"a.lib\"}}}", "NativeRequirements target 't' entry 'x' has an ill-typed value.")]
    [InlineData("NativeRequirements={t={codec=5}} NativeLibraries={t={codec={Input=\"a.lib\"}}}", "NativeRequirements target 't' entry 'codec' has an ill-typed value.", "NativeLibraries entry 'codec' requires Kind \"static\" or \"import\" after requirement expansion.")]
    [InlineData("Alias={5 \" \"}", "Alias element 1 has an ill-typed value.", "Alias requires nonempty Container paths.")]
    [InlineData("Alias={5 6}", "Alias element 1 has an ill-typed value.", "Alias element 2 has an ill-typed value.")]
    [InlineData("PackageSources={5 {PackageId=\"a\"}}", "PackageSources element 1 has an ill-typed value.", "PackageSources entries require either Store or PackageId, PackageVersion and Package.")]
    [InlineData("TestSources={5 \"*.kimi\"}", "TestSources element 1 has an ill-typed value.", "TestSources requires explicit project-relative paths without globs.")]
    [InlineData("Targets={5 \"t\"}", "Targets element 1 has an ill-typed value.")]
    [InlineData("NativeLibraries={t={5 {Name=\"codec\" Input=\"a.lib\"}}}", "NativeLibraries target 't' record 1 has an ill-typed value.", "NativeLibraries entry 'codec' requires Kind \"static\" or \"import\" after requirement expansion.")]
    [InlineData("NativeLibraries={t={{Name=\"codec\" Input=\"a.lib\"} {Name=\"codec\" Kind=\"static\" Input=\"b.lib\"}}}", "Duplicate native entry: t/codec")]
    [InlineData("Dependencies={} Dependencies=5", "Duplicate Dependencies setting.", "Dependencies must be a map.")]
    [InlineData("Dependencies={} Dependencies={b=5}", "Duplicate Dependencies setting.", "Dependencies entry 'b' has an ill-typed value.")]
    [InlineData("NativeRequirements={} NativeRequirements={t=5}", "Duplicate NativeRequirements setting.", "NativeRequirements target 't' must be a map.")]
    [InlineData("Dependencies={a={PackageId=\"a\" PackageVersion=\"1\"}} Dependencies={a={PackageId=\"a\" PackageVersion=\"1\"}}", "Duplicate Dependencies setting.")]
    [InlineData("NativeRequirements={t={codec={Kind=\"static\"}}} NativeRequirements={t={codec={Kind=\"import\"}}}", "Duplicate NativeRequirements setting.")]
    [InlineData("Test={} Test={Timeout=5}", "Duplicate Test setting.", "Test.Timeout has an ill-typed value.")]
    [InlineData("Optimization=\"O0\" Optimization=5", "Duplicate Optimization setting.", "Optimization has an ill-typed value.")]
    [InlineData("Alias={\"a\"} Alias={5}", "Duplicate Alias setting.", "Alias element 1 has an ill-typed value.")]
    [InlineData("Optimization=\"O0\" Optimization=\"O2\"", "Duplicate Optimization setting.")]

    // Test's fields, each at its path (PLAN G1716; tf1-tf9; fail-before: tf1, tf2 and tf9 "Unknown or duplicate Test setting: X" alone,
    // tf3 "Test has an ill-typed value.", tf4 the note of entry 'Y' alone, tf5-tf7 the first note alone, tf8 "Unknown or duplicate Test
    // setting: Environment" alone; tf9 also "Duplicate test environment name: x" on Windows: an environment name's case is
    // TestSettings.Validate's, at preparation).
    [InlineData("Test={Foo=1 Timeout=5}", "Unknown setting: Test.Foo", "Test.Timeout has an ill-typed value.")]
    [InlineData("Test={Timeout=\"1s\" Timeout=5}", "Duplicate Test.Timeout setting.", "Test.Timeout has an ill-typed value.")]
    [InlineData("Test={Timeout=5 DiagnosticCount=\"x\"}", "Test.Timeout has an ill-typed value.", "Test.DiagnosticCount has an ill-typed value.")]
    [InlineData("Test={Environment={X=5 Y=null}}", "Test.Environment entry 'X' has an ill-typed value.", "Test.Environment entry 'Y' has an ill-typed value.")]
    [InlineData("Test={Environment=5 Timeout=5}", "Test.Environment must be a map.", "Test.Timeout has an ill-typed value.")]
    [InlineData("Test={Environment={A=\"1\" A=5}}", "Duplicate test environment name: A", "Test.Environment entry 'A' has an ill-typed value.")]
    [InlineData("Test={1=2 Timeout=5}", "A setting name in Test must be a name.", "Test.Timeout has an ill-typed value.")]
    [InlineData("Test={Environment={} Environment={X=null}}", "Duplicate Test.Environment setting.", "Test.Environment entry 'X' has an ill-typed value.")]
    [InlineData("Test={Foo=1 Environment={X=\"a\" x=\"b\"}}", "Unknown setting: Test.Foo")]

    // A native target's name rule (PLAN G1731; nt1, nt2; fail-before: "... target entries must be mappings.", a kind the walk owns).
    [InlineData("NativeRequirements={\" \"={codec={Kind=\"static\"}}}", "NativeRequirements requires nonempty, non-blank target names.")]
    [InlineData("NativeLibraries={\" \"={codec={Kind=\"static\" Input=\"a.lib\"}}}", "NativeLibraries requires nonempty, non-blank target names.")]

    // An empty or blank entry of Targets, the sole one or beside a target, names none (IMPL 20.2, PLAN G4255; fail-before: each loaded, and
    // the check of a sole one ended in CheckFaulted_Kd).
    [InlineData("Targets={\"\"}", TargetsNote)]
    [InlineData("Targets={\"\" \"t\"}", TargetsNote)]
    [InlineData("Targets={\"t\" \" \" \"\"}", TargetsNote, TargetsNote)]

    // Optimization's two values, OutputPath's and an Input's path (IMPL 20.2, 20.4, PLAN G4364; fail-before: each loaded, so check accepted
    // it and the build alone refused it). An Input's extension is that of its target's profile; a target without one asks for a path.
    [InlineData("Optimization=\"\"", OptimizationNote)]
    [InlineData("Optimization=\"O3\"", OptimizationNote)]
    [InlineData("Optimization=\"o2\"", OptimizationNote)]
    [InlineData("OutputPath=\"\"", OutputPathNote)]
    [InlineData("OutputPath=\" \"", OutputPathNote)]
    [InlineData("OutputPath=\"out/Hello.exe\"", OutputPathNote)]
    [InlineData("OutputPath=\"-out.ll\"", OutputPathNote)]
    [InlineData("OutputPath=\"/out:Hello.ll\"", OutputPathNote)]
    [InlineData("Optimization=\"O3\" OutputPath=\"\"", OptimizationNote, OutputPathNote)]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\"}}}", "NativeLibraries entry 'codec' for x86_64-pc-windows-msvc requires an Input that is a .lib path without linker options.")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\" Input=\"native/codec.a\"}}}", "NativeLibraries entry 'codec' for x86_64-pc-windows-msvc requires an Input that is a .lib path without linker options.")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\" Input=\"/DEFAULTLIB:evil.lib\"}}}", "NativeLibraries entry 'codec' for x86_64-pc-windows-msvc requires an Input that is a .lib path without linker options.")]
    [InlineData("NativeLibraries={\"x86_64-unknown-linux-musl\"={codec={Kind=\"static\" Input=\"native/codec.lib\"}}}", "NativeLibraries entry 'codec' for x86_64-unknown-linux-musl requires an Input that is a .a path without linker options.")]
    [InlineData("NativeLibraries={t={codec={Kind=\"static\" Input=\"\"}}}", "NativeLibraries entry 'codec' for t requires an Input that is a path without linker options.")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"codec\"}}}", "NativeLibraries entry 'codec' for t requires an Input that is a path without linker options.")]
    public void AnIllTypedOrMiskindedValueFailsTheLoadWithItsOwnNote(string source, params string[] notes)
    {
        Assert.Equal(notes, Assert.Throws<ProjectConfigurationException>(() => ProjectFile.Load(Encoding.UTF8.GetBytes(source))).Failures);
    }

    // A text that does not parse has the reader's one note, with its place, also where only a brace is missing (Tinyhand 0.152; before
    // it, an unclosed group ended at the end of the file, silently).
    [Theory]
    [InlineData("OutputKind={", "Line: 1, Byte Position: 12, ")]
    [InlineData("Alias={\"a\"", "Line: 1, Byte Position: 7, ")]
    [InlineData("Alias={\"a\"}}", "Line: 1, Byte Position: 12, ")]
    public void AnUnmatchedBraceFailsTheLoadAtItsPlace(string source, string place)
        => Assert.StartsWith(place, Assert.Single(Assert.Throws<ProjectConfigurationException>(() => ProjectFile.Load(Encoding.UTF8.GetBytes(source))).Failures));

    // IMPL 20.2 (PLAN G1644): a nil setting or record field is not written, so it takes its Default as an omitted key does, with no
    // note: the loaded file is the empty file. A nil entry, target or element is an ill-typed value instead (the theory above).
    [Theory]
    [InlineData("Dependencies=null")]
    [InlineData("NativeLibraries=null")]
    [InlineData("OutputKind=null")]
    [InlineData("Optimization=null")]
    [InlineData("Alias=null")]
    [InlineData("Test={Timeout=null}")]
    [InlineData("Test=null")]
    [InlineData("Test={Environment=null}")]
    public void ANilSettingOrFieldIsNotWritten(string source)
        => Assert.Equal(
            Encoding.UTF8.GetString(TinyhandSerializer.SerializeToUtf8(new ProjectFile())),
            Encoding.UTF8.GetString(TinyhandSerializer.SerializeToUtf8(ProjectFile.Load(Encoding.UTF8.GetBytes(source))!)));

    // IMPL 20.2, 20.6.2 (PLAN G1716): every Test field written once loads, each read alone over its path, so every field has its row
    // in Test's table (TestSettings.Settings), and construction reads every kept field of the Test node; no value is its default.
    [Fact]
    public void TestFieldsAreReadAlone()
    {
        var source = "Test={Timeout=\"5s\" RecoveryGrace=\"1s\" DiagnosticCount=0 DiagnosticBytes=1 LogBytes=2 Environment={X=\"a\" Y=\"b\"}}";
        var test = ProjectFile.Load(Encoding.UTF8.GetBytes(source))!.Test;
        Assert.Equal(("5s", "1s", 0, 1, 2), (test.Timeout, test.RecoveryGrace, test.DiagnosticCount, test.DiagnosticBytes, test.LogBytes));
        Assert.Equal((2, "a", "b"), (test.Environment.Count, test.Environment.GetValueOrDefault("X"), test.Environment.GetValueOrDefault("Y")));
    }

    [Fact]
    public void IndentedNativeRequirementIsRead()
    {
        var file = ProjectFile.Load(Encoding.UTF8.GetBytes("NativeRequirements=\n  \"x86_64-pc-windows-msvc\"=\n    codec={ Kind=\"static\" ContractId=\"example.codec.v1\" }\n"))!;
        var requirement = file.NativeRequirements[TargetProfile.Windows.Target]["codec"];
        Assert.Equal(("static", "example.codec.v1", (string?)null), (requirement.Kind, requirement.ContractId, requirement.Sha256));
    }

    [Fact]
    public void NativeLibraryRecordArraysSeparateSelfAndPackageTargets()
    {
        var file = ProjectFile.Load(Encoding.UTF8.GetBytes("NativeLibraries=\n  \"x86_64-pc-windows-msvc\"=\n    {\n      Package={ PackageId=\"example.codec\" PackageVersion=\"1.0.0\" }\n      Name=\"codec\"\n      ContractId=\"example.codec.v1\"\n      Input=\"native/codec.lib\"\n    }\n    { Name=\"observer\" Kind=\"static\" Input=\"native/observer.lib\" }\n"))!;
        var supplies = file.NativeLibraries[TargetProfile.Windows.Target];
        var observer = Assert.Single(supplies);
        Assert.Equal(("observer", "static", (NativePackageTarget?)null), (observer.Key, observer.Value.Kind, observer.Value.Package));
        var codec = Assert.Single(supplies.Packaged);
        Assert.Equal(("codec", "example.codec", "1.0.0", "example.codec.v1", "native/codec.lib", (string?)null), (codec.Name, codec.Package!.PackageId, codec.Package.PackageVersion, codec.ContractId, codec.Input, codec.Kind));

        // Shorthand keys become record names, and a record array is written only when a package is targeted.
        var shorthand = ProjectFile.Load(Encoding.UTF8.GetBytes("NativeLibraries={t={codec={Kind=\"static\" Input=\"a.lib\"}}}"))!;
        Assert.Equal("codec", shorthand.NativeLibraries["t"]["codec"].Name);
        Assert.Contains("codec", Encoding.UTF8.GetString(TinyhandSerializer.SerializeToUtf8(shorthand)));
        Assert.Equal(file, ProjectFile.Load(TinyhandSerializer.SerializeToUtf8(file)), NativeSuppliesComparer.Instance);
        var clone = TinyhandSerializer.Clone(file)!.NativeLibraries[TargetProfile.Windows.Target].Packaged[0];
        Assert.Equal(codec, clone);
        Assert.NotSame(codec.Package, clone.Package);
    }

    [Theory]
    [InlineData("codec", "1", "c.v1", null, false, true)]
    [InlineData("codec", "1", null, null, false, false)]
    [InlineData("codec", "1", "other", null, false, false)]
    [InlineData("codec", "1", "c.v1", "b", false, false)]
    [InlineData("codec", "1", "c.v1", "A", false, true)]
    [InlineData("codec", "1", null, null, true, false)]
    [InlineData("unrequired", "1", null, null, false, true)]
    [InlineData("codec", "2", null, null, false, true)]
    public void PackageTargetedSuppliesMatchTheResolvedModuleRequirement(string name, string version, string? contractId, string? hashDigit, bool combined, bool valid)
    {
        var c = Compilation.CreateForTest();
        var root = c.Project.ProjectFile;
        root.Dependencies.Add("Lib", new() { PackageId = "library", PackageVersion = "1", Project = "library.kimiproj" });
        root.NativeLibraries[TargetProfile.Windows.Target] = new() { Packaged = [new() { Name = name, Package = new() { PackageId = "library", PackageVersion = version }, ContractId = contractId, Sha256 = hashDigit is null ? null : new string(hashDigit[0], 64), Input = "codec.lib" }] };
        var library = new ProjectFile { OutputKind = OutputKind.Library, PackageId = "library", PackageVersion = "1" };
        var sha256 = new string('a', 64);
        if (combined)
        {
            library.NativeLibraries[TargetProfile.Windows.Target] = new() { ["codec"] = new() { Kind = "static", ContractId = "c.v1", Input = "own.lib" } };
        }
        else
        {
            library.NativeRequirements[TargetProfile.Windows.Target] = new(StringComparer.Ordinal) { ["codec"] = new() { Kind = "static", ContractId = "c.v1", Sha256 = sha256 } };
        }

        var rootNode = new DependencyNode("root", new("root.kimiproj", root, []), -1, string.Empty);
        var libraryNode = new DependencyNode("library@1", new("library.kimiproj", library, []), 0, "Lib");
        rootNode.Edges.Add("Lib", libraryNode.Key);
        Assert.Equal(valid, c.Prepare(TargetProfile.Windows.Target, new([rootNode, libraryNode])));
        Assert.Equal(!valid, TestDiagnostics.Of(c).Any(x => x.Code == nameof(DiagnosticCode.InvalidDependencyConfiguration_Kd)));
    }

    [Theory]
    [InlineData("x.v1", "x.v1", true)]
    [InlineData(null, "x.v1", true)]
    [InlineData("x.v2", "x.v1", false)]
    [InlineData("x.v2", null, true)]
    public void SuppliesOfOneNameMergeOnlyWithAgreeingContracts(string? rootContract, string? otherContract, bool valid)
    {
        // The library does not require "extra", so only supply agreement can reject the pair.
        var c = Compilation.CreateForTest();
        var root = c.Project.ProjectFile;
        root.Dependencies.Add("Lib", new() { PackageId = "library", PackageVersion = "1", Project = "library.kimiproj" });
        root.NativeLibraries[TargetProfile.Windows.Target] = new() { Packaged = [new() { Name = "extra", Package = new() { PackageId = "library", PackageVersion = "1" }, ContractId = rootContract, Input = "root.lib" }] };
        var library = new ProjectFile { OutputKind = OutputKind.Library, PackageId = "library", PackageVersion = "1" };
        var other = new ProjectFile { OutputKind = OutputKind.Library, PackageId = "other", PackageVersion = "1" };
        other.NativeLibraries[TargetProfile.Windows.Target] = new() { Packaged = [new() { Name = "extra", Package = new() { PackageId = "library", PackageVersion = "1" }, ContractId = otherContract, Input = "other.lib" }] };
        var rootNode = new DependencyNode("root", new("root.kimiproj", root, []), -1, string.Empty);
        var libraryNode = new DependencyNode("library@1", new("library.kimiproj", library, []), 0, "Lib");
        var otherNode = new DependencyNode("other@1", new("other.kimiproj", other, []), 1, "Other");
        rootNode.Edges.Add("Lib", libraryNode.Key);
        libraryNode.Edges.Add("Other", otherNode.Key);
        Assert.Equal(valid, c.Prepare(TargetProfile.Windows.Target, new([rootNode, libraryNode, otherNode])));
    }

    // IMPL A.4, 21.3.2: a Compilation has at most 65,535 modules, the ordinals below SyntaxTable.LibraryModule. One more is refused by
    // one Resource record at preparation, which still succeeds and publishes its one outcome, AnalyzesNoModule: the sources, which the
    // resolver has read, are neither established nor parsed, no phase runs, the check completes rejected (SPEC 23.2.2;
    // Project.CheckFrontEnd) and its test presence is Unknown, since no source was parsed (SPEC 23.3).
    [Theory]
    [InlineData(65_535, true)]
    [InlineData(65_536, false)]
    public void ModuleCountIsLimitedBelowTheLibraryOrdinal(int count, bool supported)
    {
        var c = Compilation.CreateForTest();
        var input = new DependencyInput("library.kimiproj", new() { OutputKind = OutputKind.Library }, []);
        var nodes = new DependencyNode[count];
        nodes[0] = new("root", new("root.kimiproj", c.Project.ProjectFile, []), -1, string.Empty);
        for (var i = 1; i < count; i++)
        {
            nodes[i] = new($"library@{i}", input, 0, string.Empty);
        }

        Assert.True(c.Prepare(TargetProfile.Windows.Target, new(nodes)));
        Assert.Equal(supported ? count : 0, c.SourceModules.Length);
        Assert.Equal((!supported, supported ? TestPresence.No : TestPresence.Unknown), (c.AnalyzesNoModule, CheckService.ScanTestPresence(c)));
        if (supported)
        {
            Assert.Empty(TestDiagnostics.Of(c));
            return;
        }

        var error = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ModuleCountLimit_Kd), DiagnosticCategory.Resource, DiagnosticSeverity.Error), (error.Code, error.Category, error.Severity));
        Assert.Equal([("modules", "65536"), ("limit", "65535")], error.Reason!.Select(static x => (x.Name, x.Value)));
    }

    private sealed class NativeSuppliesComparer : IEqualityComparer<ProjectFile?>
    {
        public static readonly NativeSuppliesComparer Instance = new();

        public bool Equals(ProjectFile? x, ProjectFile? y)
            => x is not null && y is not null && x.NativeLibraries.Count == y.NativeLibraries.Count && x.NativeLibraries.All(pair =>
                y.NativeLibraries.TryGetValue(pair.Key, out var other) && pair.Value.Count == other.Count &&
                pair.Value.All(entry => other.TryGetValue(entry.Key, out var record) && record == entry.Value) &&
                pair.Value.Packaged.SequenceEqual(other.Packaged));

        public int GetHashCode(ProjectFile? obj) => 0;
    }

    [Fact]
    public void InvalidProgrammaticNativeRequirementsCannotPrepare()
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.NativeRequirements[TargetProfile.Windows.Target] = new(StringComparer.Ordinal) { ["codec"] = new() };
        Assert.False(c.Prepare(TargetProfile.Windows.Target));
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == nameof(DiagnosticCode.InvalidDependencyConfiguration_Kd));
    }

    // SPEC 23.1.2: each independent configuration failure is its own record: the identity, each native entry and the alias.
    [Fact]
    public void EachIndependentConfigurationFailureIsReported()
    {
        var c = Compilation.CreateForTest();
        var file = c.Project.ProjectFile;
        file.PackageId = "Bad";
        file.PackageVersion = "1";
        file.Alias = [" "];
        file.NativeRequirements[TargetProfile.Windows.Target] = new(StringComparer.Ordinal) { ["a"] = new(), ["b"] = new() };
        Assert.False(c.Prepare(TargetProfile.Windows.Target));
        var notes = ConfigurationNotes(c);
        Assert.Equal(4, notes.Length);
        Assert.All(new[] { "PackageId", "entry 'a'", "entry 'b'", "Alias" }, x => Assert.Single(notes, n => n.Contains(x, StringComparison.Ordinal)));
    }

    // SPEC 23.1.2: each failure of the graph is its own record at its module: each dependency setting and each requirement a supply
    // targeting a resolved module breaks (a missing ContractId and a different Sha256 are independent).
    [Fact]
    public void EachGraphFailureIsReported()
    {
        var c = Compilation.CreateForTest();
        var root = c.Project.ProjectFile;
        root.Dependencies.Add("Lib", new() { PackageId = "library", PackageVersion = "1", Project = "library.kimiproj" });
        var package = new NativePackageTarget { PackageId = "library", PackageVersion = "1" };
        root.NativeLibraries[TargetProfile.Windows.Target] = new()
        {
            Packaged =
            [
                new() { Name = "codec", Package = package, Sha256 = new string('b', 64), Input = "codec.lib" },
                new() { Name = "observer", Package = package, ContractId = "x", Input = "observer.lib" },
            ],
        };
        var library = new ProjectFile { OutputKind = OutputKind.Library, PackageId = "library", PackageVersion = "1" };
        library.NativeRequirements[TargetProfile.Windows.Target] = new(StringComparer.Ordinal)
        {
            ["codec"] = new() { Kind = "static", ContractId = "c.v1", Sha256 = new string('a', 64) },
            ["observer"] = new() { Kind = "static", ContractId = "o.v1" },
        };
        library.CompileTimeSettings["os"] = new() { Bool = true };
        library.CompileTimeSettings["debug"] = new() { Bool = true };
        var rootNode = new DependencyNode("root", new("root.kimiproj", root, []), -1, string.Empty);
        var libraryNode = new DependencyNode("library@1", new("library.kimiproj", library, []), 0, "Lib");
        rootNode.Edges.Add("Lib", libraryNode.Key);
        Assert.False(c.Prepare(TargetProfile.Windows.Target, new([rootNode, libraryNode])));
        var records = TestDiagnostics.Of(c);
        Assert.Equal(2, records.Count(static x => x.Code == nameof(DiagnosticCode.InvalidCompileTimeSetting_Kd)));
        Assert.Equal(3, ConfigurationNotes(c).Length);
    }

    // SPEC 23.1.2, IMPL 21.3.2: the graph's checks (each dependency setting, each supply, the module count) read its modules'
    // configurations and its shape, never the root's target, language version or settings (SPEC 19.2.1: Condition Names are fixed), so
    // each is reported beside the root's failure, which still fails preparation.
    [Theory]
    [InlineData(DiagnosticCode.UnsupportedTarget_Kd, DiagnosticCode.InvalidCompileTimeSetting_Kd)]
    [InlineData(DiagnosticCode.UnsupportedLanguageVersion_Kd, DiagnosticCode.InvalidDependencyConfiguration_Kd)]
    [InlineData(DiagnosticCode.InvalidCompileTimeSetting_Kd, DiagnosticCode.ModuleCountLimit_Kd)]
    public void ARootFailureLeavesTheGraphChecked(DiagnosticCode rootFailure, DiagnosticCode graphFailure)
    {
        var c = Compilation.CreateForTest();
        var root = c.Project.ProjectFile;
        var library = new ProjectFile { OutputKind = OutputKind.Library, PackageId = "library", PackageVersion = "1" };
        if (rootFailure == DiagnosticCode.UnsupportedLanguageVersion_Kd)
        {
            root.LangVersion = "future";
        }
        else if (rootFailure == DiagnosticCode.InvalidCompileTimeSetting_Kd)
        {
            root.CompileTimeSettings["os"] = new() { Bool = true };
        }

        if (graphFailure == DiagnosticCode.InvalidCompileTimeSetting_Kd)
        {
            library.CompileTimeSettings["os"] = new() { Bool = true };
        }
        else if (graphFailure == DiagnosticCode.InvalidDependencyConfiguration_Kd)
        {
            root.NativeLibraries[TargetProfile.Windows.Target] = new() { Packaged = [new() { Name = "codec", Package = new() { PackageId = "library", PackageVersion = "1" }, ContractId = "other", Input = "codec.lib" }] };
            library.NativeRequirements[TargetProfile.Windows.Target] = new(StringComparer.Ordinal) { ["codec"] = new() { Kind = "static", ContractId = "c.v1" } };
        }

        var nodes = new DependencyNode[graphFailure == DiagnosticCode.ModuleCountLimit_Kd ? 65_536 : 2];
        nodes[0] = new("root", new("root.kimiproj", root, []), -1, string.Empty);
        var input = new DependencyInput("library.kimiproj", library, []);
        for (var i = 1; i < nodes.Length; i++)
        {
            nodes[i] = new($"library@{i}", input, 0, string.Empty);
        }

        Assert.False(c.Prepare(rootFailure == DiagnosticCode.UnsupportedTarget_Kd ? "unknown-none-elf" : TargetProfile.Windows.Target, new(nodes)));
        Assert.Null(c.BuildMetadata);
        Assert.Equal(new[] { rootFailure.ToString(), graphFailure.ToString() }.Order(StringComparer.Ordinal), TestDiagnostics.Of(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    // SPEC 23.1.2: an invalid packaged supply leaves the merge of the valid ones checked (two records, not one).
    [Fact]
    public void AnInvalidPackagedSupplyLeavesTheOtherMergesChecked()
    {
        var package = new NativePackageTarget { PackageId = "p", PackageVersion = "1" };
        var notes = PackagedNotes(
            new() { Name = "other", Package = package, Kind = "static", Input = "o.lib" },
            new() { Name = "codec", Package = package, ContractId = "a", Input = "a.lib" },
            new() { Name = "codec", Package = package, ContractId = "b", Input = "b.lib" });
        Assert.Equal(2, notes.Length);
        Assert.Single(notes, static x => x.StartsWith("NativeLibraries record 'other'", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.StartsWith("NativeLibraries supplies of 'codec'", StringComparison.Ordinal));
    }

    // SPEC 23.1.2: each failed requirement of a packaged supply is its own record; a record without a valid Name has nothing else
    // to check (dependent).
    [Fact]
    public void EachRequirementOfAPackagedSupplyIsReported()
    {
        var package = new NativePackageTarget { PackageId = "p", PackageVersion = "1" };
        var notes = PackagedNotes(
            new() { Name = "kernel32", Package = package, Kind = "static", Input = "k.lib" },
            new() { Package = package, Kind = "static", Input = "x.lib" });
        Assert.Equal(3, notes.Length);
        Assert.Single(notes, static x => x.StartsWith("kernel32 is supplied by the compiler", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.StartsWith("NativeLibraries record 'kernel32'", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.StartsWith("NativeLibraries records targeting a Package", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckingNoLoadedProjectsFails()
    {
        var solution = new Solution(Compilation.CreateForTest().Kimigayo);
        Assert.False(await solution.Check(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckingNoConfiguredTargetsFails()
    {
        var project = Compilation.CreateForTest().Project;
        project.ProjectFile.Targets = [];
        Assert.False(await project.Check(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("PackageId=\"example.math\" PackageVersion=\"V1.0-RC+ABC\"")]
    [InlineData("PackageId=\"a.1-b2\" PackageVersion=\"1\"")]
    [InlineData("Dependencies={数学={PackageId=\"example.math\" PackageVersion=\"1\" Project=\"../Math/Math.kimiproj\"}}")]
    [InlineData("Dependencies={Math={PackageId=\"a\" PackageVersion=\"1\"} math={PackageId=\"a\" PackageVersion=\"2\"}}")]
    [InlineData("Dependencies={Math={PackageId=\"a\" PackageVersion=\"1\"}} TestDependencies={Math={PackageId=\"a\" PackageVersion=\"1\"}}")]
    [InlineData("PackageSources={{Store=\"packages\"} {PackageId=\"a\" PackageVersion=\"1\" Package=\"a.kimipkg\"}}")]
    [InlineData("Alias={} Dependencies={} TestSources={\"missing.kimi\"}")]

    // IMPL 20.2: every setting written once loads and round-trips, so every setting has its row in the walk's table.
    [InlineData("OutputKind=\"Application\" Targets={\"x86_64-pc-windows-msvc\"} PackageId=\"example.every\" PackageVersion=\"1.0.0\" LangVersion=\"0.0.2\" Alias={\"Kimi.Console\"} CompileTimeSettings={Tracing={Bool=true}} Dependencies={} PackageSources={} TestSources={} TestDependencies={} TestProjectId=\"every\" Test={Timeout=\"1s\"} NativeRequirements={} NativeLibraries={} Optimization=\"O0\" OutputPath=\"out/every.ll\"")]
    [InlineData("Dependencies=\n  Math={PackageId=\"example.math\" PackageVersion=\"1\" Project=\"../Math/Math.kimiproj\"}\n")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"static\" ContractId=\"example.codec.v1\"}}}")]
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={codec={Kind=\"import\" Sha256=\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"}}} NativeLibraries={\"x86_64-pc-windows-msvc\"={codec={Input=\"native/codec.lib\" Sha256=\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}}}")]
    [InlineData("NativeLibraries={\"x86_64-pc-windows-msvc\"={observer={Kind=\"static\" ContractId=\"o\" Input=\"native/observer.lib\"}}}")]
    [InlineData("NativeRequirements=\n  \"x86_64-pc-windows-msvc\"=\n    codec={ Kind=\"static\" ContractId=\"example.codec.v1\" }\n")]
    [InlineData("NativeRequirements={a={codec={Kind=\"static\"}} b={codec={Kind=\"import\"}}} NativeLibraries={a={codec={Input=\"codec.lib\"}}}")]
    [InlineData("NativeLibraries=\n  \"x86_64-pc-windows-msvc\"=\n    observer={ Kind=\"static\" Input=\"native/observer.lib\" }\n")]
    [InlineData("NativeLibraries={t={{Name=\"codec\" Kind=\"static\" Input=\"codec.lib\"}}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"example.codec\" PackageVersion=\"1.0.0\"} Name=\"codec\" ContractId=\"example.codec.v1\" Input=\"native/codec.lib\"} {Name=\"observer\" Kind=\"import\" Input=\"observer.lib\"}}}")]
    [InlineData("NativeLibraries={t={}}")]
    [InlineData("NativeLibraries={t={{Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"codec\" ContractId=\"a\" Input=\"a.lib\"} {Package={PackageId=\"p\" PackageVersion=\"2\"} Name=\"codec\" ContractId=\"b\" Input=\"b.lib\"} {Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"codec\" Input=\"c.lib\"}}}")]

    // The boundary of the reserved names' check (IMPL 20.4: names compare case-sensitively): another spelling is not reserved.
    [InlineData("NativeRequirements={\"x86_64-pc-windows-msvc\"={Kimi_backend={Kind=\"static\"} Kernel32={Kind=\"import\"}}}")]

    // An absolute Unix path of a library of another target, which this host need not take for one (IMPL 20.4, PLAN G4364; fail-before on
    // Windows: each was refused under every target): a target that is listed, one that is not, a supply for a package, the kernel's.
    [InlineData("Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"} NativeLibraries={\"x86_64-unknown-linux-musl\"={z={Kind=\"static\" Input=\"/usr/lib/libz.a\"}}}")]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\"} NativeLibraries={\"x86_64-unknown-linux-musl\"={z={Kind=\"static\" Input=\"/usr/lib/libz.a\"}}}")]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\"} NativeLibraries={\"x86_64-unknown-linux-musl\"={{Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"z\" Input=\"/usr/lib/libz.a\"}}}")]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\"} NativeLibraries={\"x86_64-unknown-none\"={z={Kind=\"static\" Input=\"/opt/kernel/libz.a\"}}}")]
    public void ConfigurationRoundTripsWithoutReadingSources(string source)
    {
        var file = ProjectFile.Load(Encoding.UTF8.GetBytes(source));
        Assert.NotNull(file);
        var bytes = TinyhandSerializer.SerializeToUtf8(file);
        var restored = ProjectFile.Load(bytes);
        Assert.Equal(bytes, TinyhandSerializer.SerializeToUtf8(restored));
    }

    [Fact]
    public void UnresolvedProductGraphsCannotCertifyPreparation()
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.Dependencies.Add("Math", new() { PackageId = "example.math", PackageVersion = "1", Project = "Math.kimiproj" });
        Assert.False(c.Prepare(TargetProfile.Windows.Target));
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == nameof(DiagnosticCode.UnresolvedDependencyGraph_Kd));
        Assert.Null(c.BuildMetadata);
    }

    [Theory]
    [InlineData("Math")]
    [InlineData("Geometry")]
    public void DocumentedSourceProjectsLoad(string name)
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../docs/examples/SourceDependencies", name, name + ".kimiproj"));
        Assert.NotNull(ProjectFile.Load(File.ReadAllBytes(path)));
    }

    [Fact]
    public void TestOnlyReferencesDoNotEnterProductPreparation()
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.TestDependencies.Add("Math", new() { PackageId = "example.math", PackageVersion = "1", Project = "missing.kimiproj" });
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
    }

    [Fact]
    public async Task SemanticCheckHonorsCancellation()
    {
        var c = Compilation.CreateForTest();
        var solution = new Solution(c.Kimigayo);
        solution.Projects.Add("test", c.Project);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => solution.Check(cancellation.Token));
        Assert.Null(c.Project.BuildMetadata);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmConfigurationValidationAllocatesNothing()
    {
        var supplies = "NativeLibraries={t={{Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"codec\" ContractId=\"c\" Input=\"a.lib\"} " +
            "{Package={PackageId=\"p\" PackageVersion=\"1\"} Name=\"codec\" Input=\"b.lib\"}}}";
        var text = "PackageId=\"a\" PackageVersion=\"V1+build\" Dependencies={Math={PackageId=\"b\" PackageVersion=\"2\" Project=\"Math.kimiproj\"}} " +
            "TestSources={\"tests/test.kimi\"} " + supplies;
        var file = ProjectFile.Load(Encoding.UTF8.GetBytes(text))!;
        Assert.Empty(DependencyConfiguration.Validate(file));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (DependencyConfiguration.Validate(file).Count != 0)
            {
                throw new InvalidOperationException("Dependency configuration validation failed.");
            }
        }));
    }

    private static string[] ConfigurationNotes(Compilation c)
        => TestDiagnostics.Of(c).Where(static x => x.Code == nameof(DiagnosticCode.InvalidDependencyConfiguration_Kd)).Select(static x => x.Note!).ToArray();

    private static string[] PackagedNotes(params NativeLibraryInput[] packaged)
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.NativeLibraries[TargetProfile.Windows.Target] = new() { Packaged = packaged };
        Assert.False(c.Prepare(TargetProfile.Windows.Target));
        return ConfigurationNotes(c);
    }
}
