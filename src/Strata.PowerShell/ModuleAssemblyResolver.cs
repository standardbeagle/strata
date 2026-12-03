using System.Management.Automation;
using System.Reflection;
using System.Runtime.Loader;

namespace Strata.PSModule;

/// <summary>
/// Lets PowerShell find the module's dependencies (Spectre.Console, Yoga, …) beside
/// <c>Strata.PowerShell.dll</c>, and loads the full-screen host (<c>net10.0/</c>: Terminal.Gui and
/// its dependencies) into a load context of its own. Import-Module loads <c>Strata.Dsl.dll</c> by
/// path (the manifest's RequiredAssemblies), but the assemblies it references are bound by name
/// later, when a type is first used, and the default load context does not look in a module's
/// folder.
/// </summary>
/// <remarks>
/// The handler runs only for a name the default context could not bind (an assembly PowerShell
/// itself ships, such as System.Text.Json, keeps PowerShell's copy) and only loads a file that
/// exists in the module folder. It is written in C# rather than the .psm1 because the resolve event
/// fires on whatever thread binds the assembly, including Terminal.Gui's, which has no runspace to
/// run a script block on.
/// </remarks>
public sealed class ModuleAssemblyResolver : IModuleAssemblyInitializer
{
    private static readonly string ModuleDirectory =
        Path.GetDirectoryName(typeof(ModuleAssemblyResolver).Assembly.Location) ?? AppContext.BaseDirectory;

    private static readonly object HostLock = new();

    private static int _registered;

    private static Assembly? _terminalGuiHost;

    /// <summary>Called by Import-Module: registers the resolver once per process.</summary>
    public void OnImport()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            AssemblyLoadContext.Default.Resolving += Resolve;
        }
    }

    /// <summary>
    /// Load <c>Strata.Dsl.TerminalGui</c> from <c>net10.0/</c> into the host's load context
    /// (<see cref="TerminalGuiLoadContext"/>) once per process, bind every assembly it needs now, so
    /// a missing or unloadable one fails here with its name rather than mid-app, and return it.
    /// </summary>
    /// <exception cref="FileNotFoundException">The module has no <c>net10.0/Strata.Dsl.TerminalGui.dll</c>.</exception>
    public static Assembly LoadTerminalGuiHost()
    {
        lock (HostLock)
        {
            if (_terminalGuiHost is not null)
            {
                return _terminalGuiHost;
            }

            var directory = Path.Combine(ModuleDirectory, "net10.0");
            var path = Path.Combine(directory, "Strata.Dsl.TerminalGui.dll");
            if (!File.Exists(path))
            {
                // A host process that references the full-screen host itself (a .NET 10 app with
                // the module beside it, as the tests are) ships it, and what it needs, beside the
                // manifest instead: its own dependency graph already binds them, in the default context.
                if (File.Exists(Path.Combine(ModuleDirectory, "Strata.Dsl.TerminalGui.dll")))
                {
                    return _terminalGuiHost = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName("Strata.Dsl.TerminalGui"));
                }

                throw new FileNotFoundException($"Strata.Dsl.TerminalGui.dll is not in {directory}.", path);
            }

            var context = new TerminalGuiLoadContext(directory, ModuleDirectory);
            var host = context.LoadFromAssemblyPath(path);

            // Breadth-first over the assemblies the host's context loads itself; the shared ones
            // (Strata's, the framework's) are the default context's and already bind there.
            var pending = new Queue<Assembly>();
            pending.Enqueue(host);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0)
            {
                foreach (var reference in pending.Dequeue().GetReferencedAssemblies())
                {
                    if (reference.Name is not null && seen.Add(reference.Name))
                    {
                        var bound = context.LoadFromAssemblyName(reference);
                        if (AssemblyLoadContext.GetLoadContext(bound) == context)
                        {
                            pending.Enqueue(bound);
                        }
                    }
                }
            }

            return _terminalGuiHost = host;
        }
    }

    private static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
    {
        if (string.IsNullOrEmpty(name.Name))
        {
            return null;
        }

        var candidate = Path.Combine(ModuleDirectory, name.Name + ".dll");
        return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
    }
}

/// <summary>
/// The full-screen host's load context: Terminal.Gui 2.x and the rest of <c>net10.0/</c>, apart
/// from what the host shares with the module.
/// </summary>
/// <remarks>
/// <para>Terminal.Gui 2.6 is built against System.Text.Json and Microsoft.Extensions.* 11.0, and
/// against Wcwidth's net10.0 build (its <c>Rune</c> overloads). On PowerShell 7.6 the default
/// context holds the framework's System.Text.Json 10.0 and will not bind a reference to 11.0 (the
/// failure is "the located assembly's manifest definition does not match"), and the module root's
/// Wcwidth is the netstandard2.0 build the net8.0 assemblies use. Here those names bind to the
/// <c>net10.0/</c> copies instead, side by side with the module's.</para>
/// <para>Shared through the default context: Strata's own assemblies the module root ships (the
/// host's API takes Strata.Dsl's element and store, so both sides must see one type), and every
/// framework assembly (<c>System.Text.Json.Nodes.JsonObject</c> is the store's state, so the host
/// uses the framework's System.Text.Json, whatever version Terminal.Gui was compiled against).</para>
/// </remarks>
internal sealed class TerminalGuiLoadContext(string hostDirectory, string moduleDirectory)
    : AssemblyLoadContext("Strata.TerminalGui")
{
    private static readonly HashSet<string> FrameworkNames = ReadFrameworkNames();

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        // By simple name: whatever copy the default context has or binds (the module root's, the
        // framework's), at its version.
        if (FrameworkNames.Contains(name)
            || (name.StartsWith("Strata.", StringComparison.Ordinal) && File.Exists(Path.Combine(moduleDirectory, name + ".dll"))))
        {
            return Default.LoadFromAssemblyName(new AssemblyName(name));
        }

        var own = Path.Combine(hostDirectory, name + ".dll");
        return File.Exists(own) ? LoadFromAssemblyPath(own) : null;
    }

    private static HashSet<string> ReadFrameworkNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string list)
        {
            foreach (var path in list.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                names.Add(Path.GetFileNameWithoutExtension(path));
            }
        }

        return names;
    }
}
