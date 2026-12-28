using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MatCloud.Contract;
using MatCloud.Core.Modules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Razor.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace MatCloud.Tests;

/// <summary>
/// The rules that keep a product's module out of MatCloud's code (MatDesign docs/PRODUCT-MODULES.md, section 1a, rules 1 to 4), each one a test.
/// They pass today, with MatCloud's own six modules, and bite once a module from a product's repository arrives (or one of the six moves out).
/// </summary>
public sealed partial class ModuleRuleTests
{
    /// <summary>
    /// MatCloud's own modules under src/Apps. The list only shrinks: a module moves into its product's repository and comes back as a package; a new
    /// module is never written here (docs/MODULES.md, feature stop).
    /// </summary>
    private static readonly string[] BuiltIn =
        ["MatCloud.Apps.Do", "MatCloud.Apps.Drive", "MatCloud.Apps.Note"];

    private static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MatCloud.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository (MatCloud.slnx) was not found above the tests.");
    }

    private static bool FromThisRepository(Assembly assembly)
        => assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a.Key == CloudModules.RepositoryKey && a.Value == CloudModules.Repository);

    /// <summary>The installed modules that come from a product's repository (none yet).</summary>
    private static IEnumerable<ICloudModule> ProductModules => CloudModules.All.Where(m => !FromThisRepository(m.GetType().Assembly));

    // ---- rule 1: MatCloud references a product module only as a package, through its version property ----

    [Fact]
    public void Rule1_the_host_references_no_project_of_a_product_module_and_src_Apps_holds_only_MatClouds_own_modules()
    {
        var project = XDocument.Load(Path.Combine(Root, "src", "MatCloud", "MatCloud.csproj"));
        var projects = project.Descendants("ProjectReference").Select(r => (string)r.Attribute("Include")!).ToList();
        var allowed = BuiltIn.Select(m => $@"..\Apps\{m}\{m}.csproj").Append(@"..\MatCloud.Core\MatCloud.Core.csproj").ToHashSet();
        Assert.All(projects, p => Assert.Contains(p, allowed));

        // a folder with a project (a module that moved out may leave bin/obj behind on a computer)
        var folders = Directory.GetDirectories(Path.Combine(Root, "src", "Apps")).Where(d => Directory.EnumerateFiles(d, "*.csproj").Any())
            .Select(Path.GetFileName).ToList();
        Assert.All(folders, f => Assert.Contains(f, BuiltIn));
    }

    [Fact]
    public void Rule1_a_package_of_a_product_module_is_taken_by_its_version_property()
    {
        var props = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));
        var project = XDocument.Load(Path.Combine(Root, "src", "MatCloud", "MatCloud.csproj"));
        foreach (var package in project.Descendants("PackageReference"))
        {
            var name = (string)package.Attribute("Include")!;
            var version = (string?)package.Attribute("Version") ?? string.Empty;
            if (!name.EndsWith(".CloudModule", StringComparison.Ordinal) && !name.EndsWith(".Web", StringComparison.Ordinal))
            {
                continue;
            }

            var property = VersionProperty().Match(version);
            Assert.True(property.Success, $"{name}: a module package is taken by a version property ($(<Product>ModuleVersion)), not by '{version}'.");
            Assert.Contains($"<{property.Groups[1].Value}>", props, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Rule1_no_file_of_a_product_module_is_copied_into_MatCloud()
    {
        var namespaces = ProductModules.Select(m => m.GetType().Assembly.GetName().Name!.Split('.')[0]).Distinct().ToList();
        var sources = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            foreach (var root in namespaces)
            {
                Assert.False(Regex.IsMatch(text, $@"^\s*(namespace|@namespace)\s+{Regex.Escape(root)}(\.|;|\s)", RegexOptions.Multiline),
                    $"{file} declares a namespace of the product module {root}: its code is the product's, taken as a package.");
            }
        }
    }

    // ---- rule 2: no module code of a product in MatCloud's repository (no page, partial or script of the host over one of the product) ----

    /// <summary>A Razor item of an assembly: its path (<c>/Pages/Shared/_Menu.cshtml</c>) and, for a page, its route.</summary>
    internal sealed record RazorItem(string Assembly, string Path, string? Route);

    internal static IReadOnlyList<RazorItem> RazorItems(Assembly assembly)
    {
        var name = assembly.GetName().Name!;
        return [.. new RazorCompiledItemLoader().LoadItems(assembly).Select(item => new RazorItem(name, item.Identifier, RouteOf(item)))];
    }

    private static string? RouteOf(RazorCompiledItem item)
    {
        if (item.Kind != "mvc.1.0.razor-page")
        {
            return null;
        }

        var template = item.Metadata.OfType<RazorCompiledItemMetadataAttribute>().FirstOrDefault(m => m.Key == "RouteTemplate")?.Value;
        if (template is not null && template.StartsWith('/'))
        {
            return Normalize(template);
        }

        var path = item.Identifier.StartsWith("/Pages/", StringComparison.Ordinal) ? item.Identifier["/Pages".Length..] : item.Identifier;
        path = path.EndsWith(".cshtml", StringComparison.Ordinal) ? path[..^".cshtml".Length] : path;
        return Normalize(template is null ? path : path + "/" + template);
    }

    private static string Normalize(string route)
    {
        var clean = route.ToLowerInvariant().TrimEnd('/');
        clean = clean.EndsWith("/index", StringComparison.Ordinal) ? clean[..^"/index".Length] : clean;
        return clean.Length == 0 ? "/" : clean;
    }

    /// <summary>
    /// What the host's own items would hide or replace of a product's: the same path (a page, partial, layout or _ViewStart – of several at one path only
    /// one runs) or the same route. A <c>_ViewImports.cshtml</c> does not count: it only compiles its own library and is never looked up at run time.
    /// </summary>
    internal static IReadOnlyList<string> Collisions(IEnumerable<RazorItem> product, IEnumerable<RazorItem> host)
    {
        var hostItems = host.ToList();
        var found = new List<string>();
        foreach (var item in product.Where(i => !i.Path.EndsWith("/_ViewImports.cshtml", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var other in hostItems.Where(h => string.Equals(h.Path, item.Path, StringComparison.OrdinalIgnoreCase)
                                                       || (item.Route is not null && h.Route == item.Route)))
            {
                found.Add($"{other.Assembly} {other.Path} ({other.Route}) over {item.Assembly} {item.Path} ({item.Route})");
            }
        }

        return found;
    }

    [Fact]
    public void Rule2_the_host_serves_no_page_or_partial_over_one_of_a_product_module()
    {
        // a retired module serves nothing (the host removes its application part), so its pages do not stand over the module of its product
        var retired = CloudModules.RetiredAssemblies;
        var host = AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && FromThisRepository(a) && !retired.Contains(a.GetName().Name!)).SelectMany(RazorItems).ToList();
        Assert.Contains(host, i => i.Route == "/");

        var product = ProductModules
            .SelectMany(m => new[] { m.GetType().Assembly }.Concat(m.GetType().Assembly.GetReferencedAssemblies().Select(TryLoad).OfType<Assembly>()))
            .Where(a => !FromThisRepository(a))
            .Distinct()
            .SelectMany(RazorItems);
        Assert.Empty(Collisions(product, host));

        // the scripts and styles of a product library are served from _content/<library>/: the host never puts a file there
        Assert.False(Directory.Exists(Path.Combine(Root, "src", "MatCloud", "wwwroot", "_content")), "src/MatCloud/wwwroot/_content would override a module's files.");
    }

    [Fact]
    public void Rule2_the_check_finds_a_page_or_a_partial_of_the_host_over_a_product()
    {
        RazorItem[] product = [new("Product.Web", "/Pages/Today.cshtml", "/do/today"), new("Product.Web", "/Pages/Shared/_ProductMenu.cshtml", null)];
        Assert.Single(Collisions(product, [new RazorItem("MatCloud", "/Pages/Do/Today.cshtml", "/do/today")]));
        Assert.Single(Collisions(product, [new RazorItem("MatCloud.Core", "/Pages/Shared/_ProductMenu.cshtml", null)]));
        Assert.Empty(Collisions(product, [new RazorItem("MatCloud", "/Pages/Index.cshtml", "/")]));
        Assert.Empty(Collisions([new RazorItem("Product.Web", "/Pages/_ViewImports.cshtml", null)], [new RazorItem("MatCloud", "/Pages/_ViewImports.cshtml", null)]));
        Assert.Single(Collisions([new RazorItem("Product.Web", "/Pages/_ViewStart.cshtml", null)], [new RazorItem("MatCloud.Core", "/Pages/_ViewStart.cshtml", null)]));

        // the routes are read as ASP.NET Core does: a template of its own, or the folder of the page (MatDo.Web's pages name theirs; /Do comes from the adapter's convention)
        var doPages = RazorItems(typeof(MatDo.Hosting.MatDoWeb).Assembly);
        Assert.Contains(doPages, i => i.Route == "/inbox");
        Assert.Contains(doPages, i => i.Path == "/Pages/Shared/_MatDoNav.cshtml" && i.Route is null);
    }

    private static Assembly? TryLoad(AssemblyName name)
    {
        try
        {
            return Assembly.Load(name);
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return null;
        }
    }

    // ---- rule 3: the adapter references nothing of MatCloud but the contract; the start refuses one that does, or one of another major ----

    [Fact]
    public void Rule3_every_installed_module_keeps_the_rules_of_the_SDK()
    {
        Assert.NotEmpty(CloudModules.All);
        Assert.All(CloudModules.All, m => Assert.Empty(CloudModules.Problems(m)));
    }

    [Fact]
    public void Rule3_the_start_refuses_a_module_of_another_major_or_one_that_references_MatCloud_Core()
    {
        var sdk = new AssemblyName($"{ModuleSdk.AssemblyName}, Version={ModuleSdk.Major}.0.0.0");
        var core = new AssemblyName("MatCloud.Core, Version=0.1.0.0");

        // an adapter of a product: the SDK of this major and nothing else of MatCloud is fine
        Assert.Empty(CloudModules.Problems("Product.CloudModule", [sdk, new AssemblyName("Product.Web")], null, false, []));

        // MatCloud.Core, MatCloud.Contract, the host – refused; so is a module without the SDK or of another major
        Assert.Contains(CloudModules.Problems("Product.CloudModule", [sdk, core], null, false, []), p => p.Contains("MatCloud.Core", StringComparison.Ordinal));
        Assert.NotEmpty(CloudModules.Problems("Product.CloudModule", [sdk, new AssemblyName("MatCloud.Contract")], "Real-TTX/Product", false, []));
        Assert.NotEmpty(CloudModules.Problems("Product.CloudModule", [sdk, new AssemblyName("MatCloud")], null, false, []));
        Assert.NotEmpty(CloudModules.Problems("Product.CloudModule", [new AssemblyName("Product.Web")], null, false, []));
        Assert.Contains(CloudModules.Problems("Product.CloudModule", [new AssemblyName($"{ModuleSdk.AssemblyName}, Version={ModuleSdk.Major + 1}.0.0.0")], null, false, []),
            p => p.Contains("this MatCloud speaks", StringComparison.Ordinal));

        // a product module keeps no tables in MatCloud's model, and names only DbContexts as its storage
        Assert.NotEmpty(CloudModules.Problems("Product.CloudModule", [sdk], null, true, []));
        Assert.NotEmpty(CloudModules.Problems("Product.CloudModule", [sdk], null, false, [typeof(string)]));
        Assert.Empty(CloudModules.Problems("Product.CloudModule", [sdk], null, false, [typeof(OwnSchemaContext)]));

        // MatCloud's own modules reference MatCloud.Core (until they move into their products' repositories)
        Assert.Empty(CloudModules.Problems("MatCloud.Apps.Note.NoteModule", [sdk, core], CloudModules.Repository, true, []));
    }

    [Fact]
    public void Rule3_a_modules_own_DbContext_keeps_its_tables_and_its_history_in_a_schema_of_its_own()
    {
        using (var own = new OwnSchemaContext("sdkcheck", "sdkcheck"))
        {
            Assert.Null(ModuleHost.SchemaProblem(own));
        }

        using (var noSchema = new OwnSchemaContext(null, null))
        {
            Assert.NotNull(ModuleHost.SchemaProblem(noSchema));
        }

        using (var publicSchema = new OwnSchemaContext("public", "public"))
        {
            Assert.NotNull(ModuleHost.SchemaProblem(publicSchema));
        }

        using (var historyElsewhere = new OwnSchemaContext("sdkcheck", null))
        {
            Assert.NotNull(ModuleHost.SchemaProblem(historyElsewhere));
        }
    }

    /// <summary>A module's own context as a product would make it (no database needed to read its model).</summary>
    private sealed class OwnSchemaContext(string? schema, string? historySchema) : DbContext
    {
        public DbSet<Thing> Things => Set<Thing>();

        public string Key => $"{schema}|{historySchema}";

        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql("Host=localhost;Database=none", o =>
            {
                if (historySchema is not null)
                {
                    o.MigrationsHistoryTable("__EFMigrationsHistory", historySchema);
                }
            }).ReplaceService<IModelCacheKeyFactory, SchemaCacheKey>();

        protected override void OnModelCreating(ModelBuilder model)
        {
            if (schema is not null)
            {
                model.HasDefaultSchema(schema);
            }
        }
    }

    /// <summary>One model per schema, so EF Core's cache of models does not mix the cases.</summary>
    private sealed class SchemaCacheKey : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.GetType(), ((OwnSchemaContext)context).Key, designTime);
    }

    private sealed class Thing
    {
        public long Id { get; set; }
    }

    // ---- rule 4: the contract never learns a product ----

    private static Assembly Sdk => typeof(ICloudModule).Assembly;

    [Fact]
    public void Rule4_the_SDK_references_only_NET_and_ASP_NET_Core()
    {
        Assert.Equal(ModuleSdk.AssemblyName, Sdk.GetName().Name);
        foreach (var reference in Sdk.GetReferencedAssemblies().Select(r => r.Name!))
        {
            Assert.True(reference.StartsWith("System", StringComparison.Ordinal) || reference.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                        || reference.StartsWith("Microsoft.Extensions", StringComparison.Ordinal) || reference is "netstandard" or "mscorlib",
                $"MatCloud.Modules references {reference}: the contract knows .NET and ASP.NET Core only.");
        }
    }

    [Fact]
    public void Rule4_the_SDK_holds_no_implementation_no_entity_no_page_and_nothing_of_a_product()
    {
        Assert.Empty(new RazorCompiledItemLoader().LoadItems(Sdk));
        foreach (var type in Sdk.GetTypes())
        {
            Assert.False(typeof(PageModel).IsAssignableFrom(type) || typeof(ControllerBase).IsAssignableFrom(type) || typeof(ViewComponent).IsAssignableFrom(type),
                $"{type} is a page or a controller: pages are the host's or the product's.");
            Assert.False(type.IsClass && !type.IsAbstract && !type.IsSealed && !type.Name.StartsWith('<'), $"{type}: the SDK has no base classes to derive from.");
        }

        // no app of the contract by name, and no app id as a constant
        var names = CloudApps.All.Select(a => a.Name).ToList();
        var ids = CloudApps.All.Select(a => a.Id).ToHashSet();
        foreach (var type in Sdk.GetTypes().Where(t => !t.Name.StartsWith('<')))
        {
            Assert.DoesNotContain(names, n => (type.FullName ?? type.Name).Contains(n, StringComparison.OrdinalIgnoreCase));
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(f => f.IsLiteral))
            {
                Assert.False(field.GetRawConstantValue() is string value && ids.Contains(value), $"{type}.{field.Name} is the id of an app.");
            }
        }

        var sources = Directory.GetFiles(Path.Combine(Root, "src", "MatCloud.Modules"), "*.cs", SearchOption.TopDirectoryOnly);
        Assert.NotEmpty(sources);
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            foreach (var name in names)
            {
                Assert.False(Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\b"), $"{Path.GetFileName(file)} names the app {name}: the contract never learns a product.");
            }

            Assert.DoesNotContain("CloudApps.", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Rule4_the_SDK_has_a_version_of_its_own_and_its_assembly_version_names_its_major()
    {
        var project = XDocument.Load(Path.Combine(Root, "src", "MatCloud.Modules", "MatCloud.Modules.csproj"));
        var version = Version.Parse(project.Descendants("Version").Single().Value);
        Assert.Equal(ModuleSdk.Major, version.Major);
        Assert.Equal(new Version(ModuleSdk.Major, 0, 0, 0), Sdk.GetName().Version);
    }

    [Fact]
    public void A_module_with_an_API_of_its_own_keeps_only_its_SyncCollections_in_the_general_sync()
    {
        // ThixClip and MatNote: an API of their own, no collections; ThixContacts: a web client of the general sync; an app without a module: everything
        Assert.False(CloudModules.UsesGeneralSync(CloudApps.Clip));
        Assert.False(CloudModules.KeepsInGeneralSync(CloudApps.Clip, "clips"));
        Assert.False(CloudModules.KeepsInGeneralSync(CloudApps.Note, "notes"));
        Assert.True(CloudModules.KeepsInGeneralSync(CloudApps.Contacts, "contacts"));
        Assert.True(CloudModules.UsesGeneralSync(CloudApps.Komma));
        Assert.True(CloudModules.KeepsInGeneralSync(CloudApps.Komma, "anything"));
        Assert.All(CloudModules.All, m => Assert.True(m.UsesGeneralSync || m.SyncCollections.Count == 0 || CloudModules.UsesGeneralSync(m.AppId)));
    }

    [Fact]
    public void A_module_brings_only_its_own_files_into_the_head_of_its_pages()
    {
        Assert.True(CloudModules.IsOwnFile("/_content/Product.Web/css/product.css"));
        foreach (var bad in new[] { "/css/app.css", "https://cdn.example.com/x.js", "//cdn.example.com/x.js", "/_content/", "/_content/A/../../keys/x", "/_content/A\\x.js", "javascript:alert(1)" })
        {
            Assert.False(CloudModules.IsOwnFile(bad), bad);
        }

        var styled = new FakeModule("/Product", ["/_content/Product.Web/css/product.css"], ["/_content/Product.Web/js/product.js"]);
        Assert.Empty(CloudModules.Problems(styled).Where(p => p.Contains("no file of a module", StringComparison.Ordinal)));
        Assert.Contains(CloudModules.Problems(new FakeModule("/Product", ["https://cdn.example.com/x.css"], [])), p => p.Contains("no file of a module", StringComparison.Ordinal));

        // the head of a page under the module's Home takes its files, a page of the host or of another module does not
        ICloudModule[] modules = [styled, new FakeModule("/Other", [], [])];
        Assert.Same(styled, CloudModules.ForPath(modules, "/Product"));
        Assert.Same(styled, CloudModules.ForPath(modules, "/product/Item"));
        Assert.Null(CloudModules.ForPath(modules, "/ProductX"));
        Assert.Null(CloudModules.ForPath(modules, "/"));
        Assert.Equal("/Do", CloudModules.ForPath("/Do/Inbox")!.Home);
        Assert.All(CloudModules.All, m => Assert.Empty(m.Stylesheets.Concat(m.Scripts).Where(p => !CloudModules.IsOwnFile(p))));
    }

    /// <summary>A module of a product as far as the head of its pages is concerned.</summary>
    private sealed class FakeModule(string home, IReadOnlyList<string> stylesheets, IReadOnlyList<string> scripts) : ICloudModule
    {
        public string AppId => CloudApps.Komma;

        public string Home => home;

        public string Icon => "file";

        public string MenuTitle => "Test";

        public string MenuPartial => "_TestMenu";

        public IReadOnlyList<string> Stylesheets => stylesheets;

        public IReadOnlyList<string> Scripts => scripts;

        public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
        {
        }

        public void MapEndpoints(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder routes)
        {
        }

        public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(0);

        public Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct) => Task.CompletedTask;

        public Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct) => Task.FromResult(AppUsage.None);

        public Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(AppUsage.None);
    }

    [GeneratedRegex(@"^\$\((\w+ModuleVersion)\)$")]
    private static partial Regex VersionProperty();
}
