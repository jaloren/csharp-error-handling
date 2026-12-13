using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace UnionSemantics.Tests;

/// <summary>What compiling and, when it compiles, running one probe produced.</summary>
public sealed record ProbeResult(
    IReadOnlyList<string> DiagnosticIds,
    bool Compiled,
    string Output,
    string? ExceptionType);

/// <summary>
/// Compiles a probe as a console program with the same compiler the SDK uses and runs its entry
/// point in a collectible load context.
/// </summary>
public static class ProbeCompiler
{
    private const string GlobalUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading.Tasks;
        """;

    // The test host runs on the .NET 11 runtime, so its platform assemblies carry IUnion and
    // UnionAttribute.
    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private static readonly Lock ConsoleLock = new();

    public static string ProbePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Probes", name + ".cs");

    public static ProbeResult CompileAndRun(string name)
    {
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            name,
            [
                CSharpSyntaxTree.ParseText(GlobalUsings, parseOptions),
                CSharpSyntaxTree.ParseText(File.ReadAllText(ProbePath(name)), parseOptions, ProbePath(name)),
            ],
            References,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));

        using var image = new MemoryStream();
        var emit = compilation.Emit(image);
        var ids = emit.Diagnostics
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d => d.Id)
            .Distinct()
            .Order()
            .ToList();
        if (!emit.Success)
        {
            return new ProbeResult(ids, Compiled: false, Output: "", ExceptionType: null);
        }

        image.Position = 0;
        var context = new AssemblyLoadContext(name, isCollectible: true);
        try
        {
            var entry = context.LoadFromStream(image).EntryPoint!;
            var (output, exception) = Run(entry);
            return new ProbeResult(ids, Compiled: true, output, exception?.GetType().Name);
        }
        finally
        {
            context.Unload();
        }
    }

    private static (string Output, Exception? Exception) Run(MethodInfo entry)
    {
        lock (ConsoleLock)
        {
            var original = Console.Out;
            var captured = new StringWriter();
            Console.SetOut(captured);
            try
            {
                entry.Invoke(null, entry.GetParameters().Length == 0 ? null : [Array.Empty<string>()]);
                return (captured.ToString().TrimEnd(), null);
            }
            catch (TargetInvocationException e)
            {
                return (captured.ToString().TrimEnd(), e.InnerException);
            }
            finally
            {
                Console.SetOut(original);
            }
        }
    }
}
