using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NSkia.Generator;
using NSkia.Tooling;

return await GeneratorProgram.RunAsync(args);

static partial class GeneratorProgram
{
    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int setenv(string name, string value, int overwrite);

    public static async Task<int> RunAsync(string[] args)
    {
        setenv("LIBCLANG_DISABLE_CRASH_RECOVERY", "1", 1);

        string? root = null, skiaDir = null, sysroot = null;
        var rid = SkiaFetcher.HostRid();
        var updateBaseline = false;
        string? list = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--root": root = args[++i]; break;
                case "--skia-dir": skiaDir = args[++i]; break;
                case "--sysroot": sysroot = args[++i]; break;
                case "--rid": rid = args[++i]; break;
                case "--update-baseline": updateBaseline = true; break;
                case "--list": list = args[++i]; break;
                case "-h" or "--help":
                    Console.WriteLine("NSkia.Generator [--root <repo>] [--skia-dir <unpacked Skia>] [--sysroot <dir>] [--rid linux-x64] [--update-baseline] [--list <regex>]");
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument {args[i]}");
                    return 1;
            }
        }
        root ??= FindRoot();
        void Log(string s) => Console.WriteLine(s);
        skiaDir ??= await SkiaFetcher.EnsureSkiaAsync(root, rid, Log);
        sysroot ??= SkiaFetcher.EnsureSysroot(root, "linux-x64", Log);

        var paths = new GeneratorPaths { Root = root, SkiaDir = Path.GetFullPath(skiaDir), SysrootDir = Path.GetFullPath(sysroot) };
        var config = BindingConfig.Load(paths.BindingsDir);
        var defines = HeaderParser.ReadDefines(paths.BindingsDir, "linux-x64").ToList();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var compilations = new List<(ModuleConfig, CppAst.CppCompilation)>();
        var moduleHeaders = new Dictionary<string, List<string>>();
        foreach (var module in config.Modules)
        {
            var headers = HeaderParser.ExpandHeaders(paths.SkiaDir, module.Headers);
            moduleHeaders[module.Name] = headers;
            compilations.Add((module, HeaderParser.Parse(paths, module.Name, headers, defines, module.Defines, module.Includes)));
        }
        Log($"Parsed {config.Modules.Count} modules in {sw.ElapsedMilliseconds} ms");

        var registry = new ModelRegistry();
        var collector = new Collector(paths, config, registry);
        collector.Collect(compilations);
        var builder = new Builder(config, registry);
        builder.Build();
        builder.Directors = new Directors(config, registry, builder);
        builder.Directors.Build();

        if (list != null)
        {
            var rx = new System.Text.RegularExpressions.Regex(list);
            foreach (var m in registry.AllMembers.Where(m => rx.IsMatch(m.Signature)))
                Console.WriteLine($"{m.State,-12} {m.Signature}  {m.Reason}");
            foreach (var c in registry.Classes.Where(c => rx.IsMatch(c.CppName)))
                Console.WriteLine($"{c.State,-12} class {c.CppName} kind={c.Kind} cs={c.CsQualified} {c.Reason}");
            return 0;
        }
        foreach (var header in builder.Thunks.Select(t => t.Header).Distinct()) config.HeaderGuards.MatchAll(header);
        var unused = config.UnusedEntries().ToList();
        if (unused.Count > 0)
        {
            foreach (var u in unused) Console.Error.WriteLine($"error: config entry matches nothing: {u}");
            return 2;
        }

        var hash = BindingHash(builder);
        WriteDir(paths.NativeGeneratedDir, CppEmitter.Emit(config, registry, builder, moduleHeaders, hash));
        WriteDir(paths.CsGeneratedDir, new CsEmitter(config, registry, builder).Emit(hash));
        WriteDir(paths.RustGeneratedDir, new RustEmitter(config, registry, builder).Emit(hash));
        WriteDir(Path.Combine(root, "tests", "NSkia.Tests", "Generated"), new Dictionary<string, string> { ["LayoutTests.g.cs"] = LayoutTests(registry) });
        var counts = Coverage.Write(paths.CoverageDir, config, registry, collector);
        var failures = Coverage.CheckBaseline(Path.Combine(paths.BindingsDir, "coverage-baseline.json"), counts, updateBaseline);

        var bound = registry.AllMembers.Count(m => m.State == DeclState.Bound);
        Log($"Generated {builder.Thunks.Count} thunks for {bound} bound members ({string.Join(", ", counts.Select(c => $"{c.Key} {c.Value}"))}); binding hash {hash}");
        if (failures.Count > 0)
        {
            foreach (var f in failures) Console.Error.WriteLine($"error: coverage dropped below the baseline: {f}");
            Console.Error.WriteLine("To accept the drop, run the generator with --update-baseline and commit bindings/coverage-baseline.json.");
            return 3;
        }
        return 0;
    }

    /// <summary>A generated test that compares Unsafe.SizeOf with the parsed size of every blittable struct.</summary>
    static string LayoutTests(ModelRegistry registry)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/> Generated by NSkia.Generator. Do not edit.");
        sb.AppendLine("namespace Avalonia.NSkia.Tests;");
        sb.AppendLine();
        sb.AppendLine("public partial class LayoutTests");
        sb.AppendLine("{");
        sb.AppendLine("    public static TheoryData<string, int, int> BlittableStructs => new()");
        sb.AppendLine("    {");
        foreach (var c in registry.Classes.Where(c => c.IsBound && c.Kind == ClassKind.Blittable && !c.IsStaticOnly).OrderBy(c => c.CppName, StringComparer.Ordinal))
            sb.AppendLine($"        {{ \"{c.CppName}\", {c.SizeOf}, System.Runtime.CompilerServices.Unsafe.SizeOf<{c.CsFullName}>() }},");
        sb.AppendLine("    };");
        sb.AppendLine("}");
        return sb.ToString();
    }

    static string FindRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NSkia.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Run the generator inside the NSkia repository or pass --root");
    }

    static string BindingHash(Builder builder)
    {
        var sb = new StringBuilder();
        foreach (var t in builder.Thunks.OrderBy(t => t.Name, StringComparer.Ordinal))
            sb.Append(t.Name).Append('(').AppendJoin(',', t.CParams.Select(p => p.Type)).Append(")->").Append(t.CReturn).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).Substring(0, 16);
    }

    /// <summary>Writes the files, deletes stale generated files, and leaves unchanged files untouched (stable timestamps).</summary>
    static void WriteDir(string dir, Dictionary<string, string> files)
    {
        Directory.CreateDirectory(dir);
        foreach (var existing in Directory.GetFiles(dir))
            if (!files.ContainsKey(Path.GetFileName(existing)))
                File.Delete(existing);
        foreach (var (name, content) in files)
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path) && File.ReadAllText(path) == content) continue;
            File.WriteAllText(path, content);
        }
    }
}
