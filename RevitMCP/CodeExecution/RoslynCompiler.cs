using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
#if NET8_0_OR_GREATER
using System.Runtime.Loader;
#endif

namespace RevitMCP;

internal static class RoslynCompiler
{
    private static readonly Lazy<MetadataReference[]> References = new(CreateReferences);

    private static MetadataReference[] CreateReferences()
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            typeof(object).Assembly.Location, typeof(Enumerable).Assembly.Location,
            typeof(UIApplication).Assembly.Location, typeof(Document).Assembly.Location,
            typeof(Uri).Assembly.Location, typeof(List<>).Assembly.Location
        };
#if NET8_0_OR_GREATER
        var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        foreach (var file in trusted.Split(Path.PathSeparator))
            if (Path.GetDirectoryName(file) == runtime && Path.GetFileName(file).StartsWith("System.", StringComparison.Ordinal))
                paths.Add(file);
#else
        foreach (var name in new[] { "System.Runtime.dll", "netstandard.dll" })
        {
            var file = Path.Combine(runtime, "Facades", name);
            if (File.Exists(file)) paths.Add(file);
        }
#endif
        return paths.Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    }

    public static byte[] Compile(string code, CancellationToken token, out string[] errors)
    {
        var source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Autodesk.Revit.DB;
            using Autodesk.Revit.UI;
            public static class RevitSnippet
            {
                public static object Run(UIApplication uiApp, Document doc)
                {
            #line 1 "snippet"
            """ + "\n" + code + "\n#line default\nreturn null;\n}\n}";
        var syntax = CSharpSyntaxTree.ParseText(source, cancellationToken: token);
        var compilation = CSharpCompilation.Create("Mcp_" + Guid.NewGuid().ToString("N"),
            new[] { syntax }, References.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream, cancellationToken: token);
        errors = emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)
            .Take(30).Select(d => d.ToString()).ToArray();
        return emitted.Success ? stream.ToArray() : null;
    }

    public static object Invoke(byte[] bytes, UIApplication app, Document doc)
    {
#if NET8_0_OR_GREATER
        var context = new AssemblyLoadContext(null, true);
        context.Resolving += (_, name) => new[] { typeof(Document).Assembly, typeof(UIApplication).Assembly }
            .FirstOrDefault(a => a.GetName().Name == name.Name);
        try
        {
            var assembly = context.LoadFromStream(new MemoryStream(bytes));
            return InvokeAssembly(assembly, app, doc);
        }
        finally { context.Unload(); }
#else
        return InvokeAssembly(Assembly.Load(bytes), app, doc);
#endif
    }

    private static object InvokeAssembly(Assembly assembly, UIApplication app, Document doc)
    {
        var raw = assembly.GetType("RevitSnippet").GetMethod("Run").Invoke(null, new object[] { app, doc });
        if (raw == null) return null;
        if (raw is System.Threading.Tasks.Task) throw new InvalidOperationException("Return a synchronous value.");
        return JToken.FromObject(raw, Newtonsoft.Json.JsonSerializer.Create(new Newtonsoft.Json.JsonSerializerSettings
        {
            ContractResolver = new PlainResultResolver()
        }));
    }

    private sealed class PlainResultResolver : Newtonsoft.Json.Serialization.DefaultContractResolver
    {
        protected override Newtonsoft.Json.Serialization.JsonContract CreateContract(Type type)
        {
            if (type.Namespace?.StartsWith("Autodesk.Revit", StringComparison.Ordinal) == true)
                throw new InvalidOperationException("Return plain values instead of Revit objects.");
            return base.CreateContract(type);
        }
    }
}
