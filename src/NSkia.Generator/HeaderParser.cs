using System.Text.RegularExpressions;
using CppAst;

namespace NSkia.Generator;

/// <summary>Paths the generator reads: the unpacked Skia archive and the parse sysroot.</summary>
sealed class GeneratorPaths
{
    public required string Root { get; init; }
    public required string SkiaDir { get; init; }
    public required string SysrootDir { get; init; }

    public string BindingsDir => Path.Combine(Root, "bindings");
    public string NativeGeneratedDir => Path.Combine(Root, "native", "generated");
    public string CsGeneratedDir => Path.Combine(Root, "src", "NSkia", "Generated");
    public string RustGeneratedDir => Path.Combine(Root, "rust", "nskia-sys", "src", "generated");
    public string CoverageDir => Path.Combine(Root, "artifacts", "coverage");
}

static class HeaderParser
{
    /// <summary>Expands the header globs of a module ("include/core/*.h") into sorted relative paths.</summary>
    public static List<string> ExpandHeaders(string skiaDir, IEnumerable<string> globs)
    {
        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var glob in globs)
        {
            var dir = Path.GetDirectoryName(glob)!;
            var pattern = Path.GetFileName(glob);
            var full = Path.Combine(skiaDir, dir);
            if (!Directory.Exists(full))
                throw new DirectoryNotFoundException($"Header directory not found: {full}");
            var matched = Directory.GetFiles(full, pattern).Select(f => Path.Combine(dir, Path.GetFileName(f)).Replace('\\', '/')).ToList();
            if (matched.Count == 0)
                throw new FileNotFoundException($"Header glob matches nothing: {glob}");
            foreach (var m in matched) result.Add(m);
        }
        return result.ToList();
    }

    public static bool MatchesGlob(string relativePath, string glob)
    {
        var regex = "^" + Regex.Escape(glob).Replace("\\*", "[^/]*") + "$";
        return Regex.IsMatch(relativePath, regex);
    }

    public static IEnumerable<string> ReadDefines(string bindingsDir, string rid)
    {
        foreach (var file in new[] { "defines.linux.rsp", $"defines.{rid}.rsp" })
        {
            var path = Path.Combine(bindingsDir, file);
            if (!File.Exists(path))
            {
                if (file == "defines.linux.rsp") throw new FileNotFoundException("The Skia defines are missing", path);
                continue;
            }
            foreach (var line in File.ReadAllLines(path))
            {
                var t = line.Trim();
                if (t.Length > 0) yield return t;
            }
        }
    }

    public static CppCompilation Parse(GeneratorPaths paths, string moduleName, IReadOnlyList<string> headers, IEnumerable<string> defines,
        IEnumerable<string>? moduleDefines = null, IEnumerable<string>? moduleIncludes = null)
    {
        var text = string.Join("\n", headers.Select(h => $"#include \"{h}\""));
        var opts = new CppParserOptions
        {
            ParserKind = CppParserKind.Cpp,
            ParseSystemIncludes = false,
            TargetCpu = CppTargetCpu.X86_64,
            TargetSystem = "linux",
            TargetAbi = "gnu",
            ParseComments = false,
        };
        opts.AdditionalArguments.AddRange(["-std=c++20", "-xc++", "-nostdinc", "-nostdinc++", "-Wno-pragma-once-outside-header"]);
        opts.AdditionalArguments.AddRange(defines);
        opts.AdditionalArguments.AddRange((moduleDefines ?? []).Select(d => "-D" + d));
        foreach (var dir in moduleIncludes ?? []) opts.IncludeFolders.Add(Path.Combine(paths.Root, dir));
        foreach (var d in new[]
                 {
                     "include/c++/11", "include/x86_64-linux-gnu/c++/11", "include/c++/11/backward",
                     "clang/include", "include/x86_64-linux-gnu", "include",
                 })
            opts.SystemIncludeFolders.Add(Path.Combine(paths.SysrootDir, d));
        opts.IncludeFolders.Add(paths.SkiaDir);
        opts.IncludeFolders.Add(Path.Combine(paths.SkiaDir, "include/third_party/vulkan"));

        var compilation = CppParser.Parse(text, opts);
        var errors = compilation.Diagnostics.Messages.Where(m => m.Type == CppLogMessageType.Error).ToList();
        if (errors.Count > 0)
        {
            foreach (var e in errors.Take(20)) Console.Error.WriteLine($"[{moduleName}] {e}");
            throw new InvalidOperationException($"Parsing module '{moduleName}' failed with {errors.Count} errors");
        }
        return compilation;
    }
}
