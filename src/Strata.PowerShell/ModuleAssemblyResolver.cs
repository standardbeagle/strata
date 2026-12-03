using System.Management.Automation;
using System.Reflection;
using System.Runtime.Loader;

namespace Strata.PSModule;

/// <summary>
/// Lets PowerShell find the module's dependencies (Spectre.Console, Yoga, …) beside
/// <c>Strata.PowerShell.dll</c>, and on .NET 10+ the full-screen host's (Terminal.Gui, …) in its
/// <c>net10.0</c> subfolder. Import-Module loads <c>Strata.Dsl.dll</c> by path (the manifest's
/// RequiredAssemblies) and Show-StrataApp loads <c>Strata.Dsl.TerminalGui.dll</c>, but the assemblies
/// they reference are bound by name later, when a type is first used, and the default load context
/// does not look in a module's folder.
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

    private static int _registered;

    /// <summary>Called by Import-Module: registers the resolver once per process.</summary>
    public void OnImport()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            AssemblyLoadContext.Default.Resolving += Resolve;
        }
    }

    private static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
    {
        if (string.IsNullOrEmpty(name.Name))
        {
            return null;
        }

        // On .NET 10+ the full-screen host's folder comes first: it holds the net10.0 builds of the
        // shared dependencies, which Terminal.Gui needs (Wcwidth's net10.0 build has the Rune
        // overloads its netstandard2.0 build in the module root lacks) and which are supersets of
        // the root copies the net8.0 Strata assemblies were built against.
        var directories = Environment.Version.Major >= 10
            ? new[] { Path.Combine(ModuleDirectory, "net10.0"), ModuleDirectory }
            : new[] { ModuleDirectory };
        foreach (var directory in directories)
        {
            var candidate = Path.Combine(directory, name.Name + ".dll");
            if (File.Exists(candidate))
            {
                return context.LoadFromAssemblyPath(candidate);
            }
        }

        return null;
    }
}
