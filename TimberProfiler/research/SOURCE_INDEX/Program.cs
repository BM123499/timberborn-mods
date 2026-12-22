using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: SourceIndexer CORPUS OUTPUT.ndjson [MANAGED_OR_EXTRA_DLL_DIR ...]");
    return 2;
}
var corpus = Path.GetFullPath(args[0]);
string Relative(string path) => Path.GetRelativePath(corpus, path).Replace('\\', '/');
using var output = new StreamWriter(args[1]);
void Emit(string table, object row) => output.WriteLine(JsonSerializer.Serialize(new { table, row }));
void Issue(string scope, string key, string code, string message, int? at = null) =>
    Emit("issues", new { scope, key, code, message, line = at });

var all = Directory.EnumerateFiles(corpus, "*", SearchOption.AllDirectories)
    .Where(path => !Relative(path).Split('/').Contains(".git"))
    .Order(StringComparer.Ordinal).ToArray();
var projects = all.Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(path =>
{
    var directory = Path.GetDirectoryName(path)!;
    var name = Path.GetFileNameWithoutExtension(path);
    var dependencyRows = new List<(string Kind, string Name, string? Hint)>();
    try
    {
        var document = XDocument.Load(path);
        name = document.Descendants().FirstOrDefault(x => x.Name.LocalName == "AssemblyName")?.Value ?? name;
        foreach (var item in document.Descendants().Where(x =>
            x.Name.LocalName is "Reference" or "ProjectReference" or "PackageReference"))
        {
            var include = item.Attribute("Include")?.Value;
            if (include is not null)
                dependencyRows.Add((item.Name.LocalName, include, item.Elements().FirstOrDefault(x =>
                    x.Name.LocalName == "HintPath")?.Value));
        }
    }
    catch (Exception ex) { Issue("project", Relative(path), "PROJECT", ex.Message); }
    var id = Relative(directory);
    foreach (var edge in dependencyRows)
        Emit("dependencies", new { assembly = id, kind = edge.Kind, target = edge.Name, hint = edge.Hint });
    return new Project(id, name, directory, Relative(path));
}).ToArray();
var byDirectory = projects.GroupBy(p => p.Directory, StringComparer.OrdinalIgnoreCase)
    .ToDictionary(g => g.Key, g => g.OrderBy(p => p.ProjectFile, StringComparer.Ordinal).ToArray(),
        StringComparer.OrdinalIgnoreCase);
foreach (var pair in byDirectory.Where(p => p.Value.Length > 1))
    Issue("project", Relative(pair.Key), "MULTIPLE_PROJECTS", "Files assigned to the first project by path.");

var unmatched = new Dictionary<string, Project>(StringComparer.Ordinal);
Project Owner(string path)
{
    for (var dir = Path.GetDirectoryName(path); dir is not null && dir.Length >= corpus.Length; dir = Path.GetDirectoryName(dir))
        if (byDirectory.TryGetValue(dir, out var matches)) return matches[0];
    var parts = Relative(path).Split('/');
    var id = parts.Length == 1 ? "." : parts[0];
    if (!unmatched.TryGetValue(id, out var project))
        unmatched.Add(id, project = new Project(id, id, Path.Combine(corpus, id), null));
    return project;
}
var filesByProject = all.Where(x => x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
    .GroupBy(Owner).ToDictionary(g => g.Key, g => g.ToArray());

var references = new Dictionary<string, (PortableExecutableReference Reference, string Path)>(StringComparer.OrdinalIgnoreCase);
for (var i = 2; i < args.Length; i++)
{
    var directory = Path.GetFullPath(args[i]);
    foreach (var dll in Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.Ordinal))
    {
        try
        {
            using var stream = File.OpenRead(dll);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata || !pe.GetMetadataReader().IsAssembly)
            {
                Issue("reference", Path.GetFileName(dll), "NO_ASSEMBLY_METADATA", "DLL is not a managed assembly.");
                continue;
            }
            var reader = pe.GetMetadataReader();
            var definition = reader.GetAssemblyDefinition();
            var name = reader.GetString(definition.Name);
            if (references.ContainsKey(name))
            {
                Issue("reference", name, "DUPLICATE_REFERENCE", Path.GetFileName(dll) + " ignored; earlier directory wins.");
                continue;
            }
            references.Add(name, (MetadataReference.CreateFromFile(dll), dll));
            Emit("metadata_assemblies", new { name, file = Path.GetFileName(dll), input = i - 1,
                version = definition.Version.ToString(), mvid = reader.GetGuid(reader.GetModuleDefinition().Mvid).ToString(),
                types = reader.TypeDefinitions.Count, methods = reader.MethodDefinitions.Count });
            foreach (var handle in reader.AssemblyReferences)
            {
                var reference = reader.GetAssemblyReference(handle);
                Emit("metadata_dependencies", new { assembly = name, target = reader.GetString(reference.Name),
                    version = reference.Version.ToString() });
            }
        }
        catch (Exception ex) { Issue("reference", Path.GetFileName(dll), "REFERENCE", ex.Message); }
    }
}

var families = new (string Family, string Pattern)[]
{
    ("timing", @"\b(Stopwatch|ElapsedTicks|ElapsedMilliseconds|GetTimestamp|Time\.realtimeSinceStartup\w*|unscaledDeltaTime|deltaTime)\b"),
    ("unity_profiling", @"\b(ProfilerMarker|CustomSampler|ProfilerRecorder|Recorder\.Get|ProfilerCounter(?:Value)?|BeginSample|EndSample|ProfilerCategory|FrameTimingManager|FrameTiming|Unity\.Profiling|Profiler\.Get\w+|Profiler\.enabled|Profiler\.logFile)\b"),
    ("alloc_gc", @"\b(GC\.(?:Collect|Get\w+|CollectionCount)|GCHandle|GCAllocated|Get(?:Mono|TotalAllocated|TotalReserved|AllocatedBytes)\w+|MemoryProfiler|MemorySnapshot|ProfilerRecorder)\b"),
    ("diagnostics", @"\b(\w*Benchmark\w*|\w*SnapshotCollector\w*|\w*PerformanceSampl\w*|\w*TimerMetric\w*|\w*Metrics(?:Service|Context|Repository)\w*|\w*Profiler\w*|\w*Diagnostic\w*|\w*Trace\w*|\w*FrameRate\w*|\w*FramesPerSecond\w*)\b"),
    ("framework_point", @"\b(\w*(?:Dispatch|Registr|Lifecycle|Updater|Scheduler|Tickable|EventBus|Adapter|Callback|Binder|Configurator)\w*)\b"),
    ("thread_sync", @"\b(Interlocked|Volatile|SpinWait|Monitor|lock|SemaphoreSlim|WaitHandle|ManualResetEvent\w*|Concurrent\w+|Thread(?:Pool|Local|Static|Safe)?|SynchronizationContext|CancellationToken)\b"),
    ("task_job", @"\b(IJob\w*|JobHandle|JobSystem|Task\.Run|Task<|TaskCompletionSource|Parallelizer\w*|ThreadPool|BurstCompile|ScheduleParallel|QueueUserWorkItem)\b"),
    ("registration_dispatch", @"\b(Register\w*|Unregister\w*|Subscribe\w*|Unsubscribe\w*|Dispatch\w*|Post\w*|Publish\w*|DynamicInvoke|GetInvocationList|CreateDelegate|SendMessage|StartCoroutine)\s*[(<]"),
    ("di", @"\b(Bind(?:Multi|Factory|Instance)?|To(?:Existing|Provider|Instance)?|AsSingleton|AsTransient|GetInstance|CreateChildContainer|Context|Inject)\s*[(<]"),
    ("workload", @"\b(\w*(?:Count|Counter|Budget|Throughput|Capacity|QueueLength|Pending|ExpectedRuns|BatchSize|BucketIndex)\w*)\b")
};
var patterns = families.Select(x => (x.Family, Regex: new Regex(x.Pattern,
    RegexOptions.CultureInvariant | RegexOptions.Compiled))).ToArray();
var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
var show = SymbolDisplayFormat.CSharpErrorMessageFormat;
string? SymbolId(ISymbol? symbol)
{
    if (symbol is null) return null;
    if (symbol is IMethodSymbol method && method.ReducedFrom is not null) symbol = method.ReducedFrom;
    symbol = symbol.OriginalDefinition;
    var id = symbol.GetDocumentationCommentId();
    return id is null ? null : symbol.ContainingAssembly?.Name + "|" + id;
}
string At(string? display) => display ?? "";
int startLine(SyntaxNode node) => node.SyntaxTree.GetLineSpan(node.Span).StartLinePosition.Line + 1;
void ScanFile(Project project, ParsedFile file, SemanticModel? model)
{
    var root = file.Tree.GetRoot();
    var currentNamespaces = new HashSet<string>(StringComparer.Ordinal);
    var declarations = new Dictionary<SyntaxNode, string>();
    string? ParentId(SyntaxNode n) => n.Ancestors().Select(a => declarations.GetValueOrDefault(a))
        .FirstOrDefault(value => value is not null);
    foreach (var node in root.DescendantNodes())
    {
        if (node is BaseNamespaceDeclarationSyntax ns)
        {
            var fullname = string.Join(".", ns.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse().Select(x => x.Name.ToString()));
            if (currentNamespaces.Add(fullname)) Emit("namespaces", new { assembly = project.Id, file = file.Path,
                name = fullname, line = startLine(node) });
            continue;
        }
        var kind = node switch
        {
            BaseTypeDeclarationSyntax or DelegateDeclarationSyntax => "type",
            BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AccessorDeclarationSyntax => "method",
            AnonymousFunctionExpressionSyntax => "lambda",
            PropertyDeclarationSyntax or IndexerDeclarationSyntax => "property",
            VariableDeclaratorSyntax v when v.Parent?.Parent is FieldDeclarationSyntax => "field",
            VariableDeclaratorSyntax v when v.Parent?.Parent is EventFieldDeclarationSyntax => "event",
            EventDeclarationSyntax => "event",
            _ => null
        };
        if (kind is null) continue;
        var line = startLine(node);
        var declared = node is AnonymousFunctionExpressionSyntax ? null : model?.GetDeclaredSymbol(node);
        var canonical = SymbolId(declared);
        var id = canonical ?? $"{project.Id}|{file.Path}|{node.SpanStart}";
        declarations[node] = id;
        var name = declared?.Name ?? node switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
            DelegateDeclarationSyntax del => del.Identifier.ValueText,
            MethodDeclarationSyntax m => m.Identifier.ValueText,
            LocalFunctionStatementSyntax fn => fn.Identifier.ValueText,
            ConstructorDeclarationSyntax c => c.Identifier.ValueText,
            AccessorDeclarationSyntax a => a.Keyword.ValueText,
            PropertyDeclarationSyntax p => p.Identifier.ValueText,
            EventDeclarationSyntax e => e.Identifier.ValueText,
            VariableDeclaratorSyntax v => v.Identifier.ValueText,
            AnonymousFunctionExpressionSyntax => "(lambda)",
            _ => node.Kind().ToString()
        };
        var signature = declared switch
        {
            IMethodSymbol m => m.ToDisplayString(show) + " -> " + m.ReturnType.ToDisplayString(show),
            not null => declared.ToDisplayString(show),
            _ => string.Join(" ", node.ChildNodesAndTokens().TakeWhile(t => !t.IsKind(SyntaxKind.Block)
                && !t.IsKind(SyntaxKind.ArrowExpressionClause) && !t.IsKind(SyntaxKind.OpenBraceToken))
                .Select(t => t.ToString())).ReplaceLineEndings(" ")
        };
        if (signature.Length > 800) signature = signature[..800];
        var namespaceName = declared?.ContainingNamespace?.ToDisplayString() ?? string.Join(".", node.Ancestors()
            .OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(x => x.Name.ToString()));
        Emit("symbols", new { assembly = project.Id, file = file.Path, id, canonical, parent = ParentId(node),
            line, end_line = file.Tree.GetLineSpan(node.Span).EndLinePosition.Line + 1, kind, syntax = node.Kind().ToString(),
            name, signature, @namespace = namespaceName,
            declared_type = declared?.ContainingType?.ToDisplayString(show),
            flags = declared is null ? null : $"{declared.DeclaredAccessibility}|static={declared.IsStatic}|virtual={declared.IsVirtual}|abstract={declared.IsAbstract}|override={declared.IsOverride}" });
        if (declared is IMethodSymbol method && method.OverriddenMethod is { } overridden)
            Emit("relations", new { assembly = project.Id, file = file.Path, line, origin = id, kind = "overrides",
                target = SymbolId(overridden), text = overridden.ToDisplayString(show) });
        if (node is BaseTypeDeclarationSyntax typeNode && typeNode.BaseList is { } baseList)
        {
            foreach (var baseType in baseList.Types)
            {
                var symbol = model?.GetTypeInfo(baseType.Type).Type;
                Emit("relations", new { assembly = project.Id, file = file.Path, line = startLine(baseType), origin = id,
                    kind = symbol?.TypeKind switch { TypeKind.Interface => "interface", TypeKind.Class => "base", _ => "base_or_interface" },
                    target = symbol is IErrorTypeSymbol ? null : SymbolId(symbol), text = baseType.Type.ToString() });
            }
        }
        if (declared is INamedTypeSymbol named && node is BaseTypeDeclarationSyntax)
        {
            foreach (var iface in named.AllInterfaces)
            {
                Emit("relations", new { assembly = project.Id, file = file.Path, line, origin = id,
                    kind = "all_interfaces", target = SymbolId(iface), text = iface.ToDisplayString(show) });
                foreach (var member in iface.GetMembers())
                {
                    if (named.FindImplementationForInterfaceMember(member) is not { } implementation) continue;
                    Emit("relations", new { assembly = project.Id, file = file.Path, line, origin = id,
                        kind = "implements_member", target = SymbolId(member),
                        text = SymbolId(implementation) ?? implementation.ToDisplayString(show) });
                }
            }
        }
    }

    void Edge(SyntaxNode node, string kind, string spelling, string name, SymbolInfo info, IMethodSymbol? executable = null)
    {
        var symbol = executable ?? info.Symbol;
        var candidates = string.Join(";", info.CandidateSymbols.Take(8)
            .Select(s => SymbolId(s) ?? s.ToDisplayString(show)));
        var targetId = SymbolId(symbol);
        if (targetId is null && symbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction }
            && symbol.DeclaringSyntaxReferences.FirstOrDefault() is { } source)
            targetId = $"{project.Id}|{source.SyntaxTree.FilePath}|{source.Span.Start}";
        Emit("edges", new { assembly = project.Id, file = file.Path, line = startLine(node),
            column = file.Tree.GetLineSpan(node.Span).StartLinePosition.Character + 1, origin = ParentId(node),
            kind, name, spelling = spelling.Length > 300 ? spelling[..300] : spelling,
            target = targetId, target_assembly = symbol?.ContainingAssembly?.Name,
            display = symbol?.ToDisplayString(show), status = model is null ? "syntax_only"
                : symbol is not null ? "bound" : info.CandidateSymbols.Length > 0 ? info.CandidateReason.ToString() : "unresolved",
            candidates = candidates.Length == 0 ? null : candidates });
    }
    foreach (var node in root.DescendantNodes())
    {
        switch (node)
        {
            case InvocationExpressionSyntax invocation:
                var callName = invocation.Expression switch
                {
                    MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
                    MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
                    SimpleNameSyntax simple => simple.Identifier.ValueText,
                    _ => invocation.Expression.Kind().ToString()
                };
                var info = model?.GetSymbolInfo(invocation) ?? default;
                Edge(node, info.Symbol is IMethodSymbol m && m.MethodKind == MethodKind.DelegateInvoke
                    ? "delegate_invoke" : "call", invocation.Expression.ToString(), callName, info);
                break;
            case ObjectCreationExpressionSyntax creation:
                Edge(node, "new", creation.Type.ToString(), creation.Type.ToString(), model?.GetSymbolInfo(node) ?? default);
                break;
            case ImplicitObjectCreationExpressionSyntax:
                Edge(node, "new", "new", "(target-typed new)", model?.GetSymbolInfo(node) ?? default);
                break;
            case ConstructorInitializerSyntax initializer:
                Edge(node, "constructor_initializer", initializer.ThisOrBaseKeyword.ValueText,
                    initializer.ThisOrBaseKeyword.ValueText, model?.GetSymbolInfo(node) ?? default);
                break;
            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                    || assignment.IsKind(SyntaxKind.SubtractAssignmentExpression):
                var subscription = model?.GetSymbolInfo(assignment.Left) ?? default;
                if (subscription.Symbol is IEventSymbol)
                    Edge(node, assignment.IsKind(SyntaxKind.AddAssignmentExpression) ? "event_add" : "event_remove",
                        assignment.Left.ToString(), At(subscription.Symbol.Name), subscription);
                Callback(assignment.Right);
                break;
            case ArgumentSyntax argument:
                Callback(argument.Expression);
                break;
            case AssignmentExpressionSyntax assign:
                Callback(assign.Right);
                break;
            case EqualsValueClauseSyntax value:
                Callback(value.Value);
                break;
        }
    }
    void Callback(ExpressionSyntax expression)
    {
        if (model is null || expression is not (SimpleNameSyntax or MemberAccessExpressionSyntax or MemberBindingExpressionSyntax))
            return;
        var info = model.GetSymbolInfo(expression);
        var type = model.GetTypeInfo(expression).ConvertedType;
        if (type?.TypeKind == TypeKind.Delegate && info.Symbol is IMethodSymbol callback)
            Edge(expression, "method_group", expression.ToString(), callback.Name, info);
    }

    var semantic = model is not null;
    for (var i = 0; i < file.Lines.Length; i++)
        foreach (var (family, regex) in patterns)
        {
            var terms = regex.Matches(file.Lines[i]).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal);
            foreach (var term in terms) Emit("signals", new { assembly = project.Id, file = file.Path, line = i + 1, family, term });
        }
    Emit("files", new { assembly = project.Id, path = file.Path, sha256 = file.Hash, lines = file.Lines.Length,
        role = file.Role, semantic = semantic ? 1 : 0, state = "indexed" });
}

foreach (var project in projects.Concat(unmatched.Values).OrderBy(p => p.Id, StringComparer.Ordinal))
{
    var paths = filesByProject.GetValueOrDefault(project) ?? Array.Empty<string>();
    Emit("assemblies", new { id = project.Id, name = project.Name, project_file = project.ProjectFile,
        origin = project.Id.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) ? "mod"
          : project.ProjectFile is null ? "unassigned" : "game",
        metadata = references.ContainsKey(project.Name) ? 1 : 0 });
    var parsed = new List<ParsedFile>();
    foreach (var path in paths)
    {
        var relative = Relative(path);
        var role = relative.Split('/').Any(n => n.Equals("obj", StringComparison.OrdinalIgnoreCase)
                || n.Equals("bin", StringComparison.OrdinalIgnoreCase)) ? "generated"
            : relative.EndsWith("/Properties/AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase) ? "assembly_info" : "source";
        try
        {
            var raw = File.ReadAllBytes(path);
            var text = File.ReadAllText(path);
            var tree = CSharpSyntaxTree.ParseText(text, parseOptions, relative);
            foreach (var error in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
                Issue("syntax", relative, error.Id, error.GetMessage(), error.Location.GetLineSpan().StartLinePosition.Line + 1);
            parsed.Add(new ParsedFile(relative, Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant(), role,
                text.ReplaceLineEndings("\n").Split('\n'), tree));
        }
        catch (Exception ex)
        {
            Issue("file", relative, "READ_PARSE_EXCEPTION", ex.Message);
            Emit("files", new { assembly = project.Id, path = relative, role, semantic = 0, state = "failed" });
        }
    }

    CSharpCompilation? compilation = null;
    if (references.Count != 0 && project.ProjectFile is not null)
        compilation = CSharpCompilation.Create(project.Name, parsed.Where(p => p.Role != "generated").Select(p => p.Tree),
            references.Where(r => !string.Equals(r.Key, project.Name, StringComparison.OrdinalIgnoreCase)).Select(r => r.Value.Reference),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false,
                allowUnsafe: true, metadataImportOptions: MetadataImportOptions.All));
    foreach (var file in parsed)
    {
        try { ScanFile(project, file, file.Role == "generated" ? null : compilation?.GetSemanticModel(file.Tree, true)); }
        catch (Exception ex)
        {
            Issue("file", file.Path, "INDEX_EXCEPTION", ex.ToString());
            Emit("files", new { assembly = project.Id, path = file.Path, sha256 = file.Hash,
                lines = file.Lines.Length, role = file.Role, semantic = 0, state = "partial" });
        }
    }
    if (paths.Length > 0) Console.Error.WriteLine($"{project.Id}: {parsed.Count}/{paths.Length}");
}
return 0;

record Project(string Id, string Name, string Directory, string? ProjectFile);
record ParsedFile(string Path, string Hash, string Role, string[] Lines, SyntaxTree Tree);
