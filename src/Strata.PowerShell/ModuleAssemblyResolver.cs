using System.Management.Automation;
using System.Reflection;
using System.Runtime.Loader;

namespace Strata.PSModule;

/// <summary>
/// Lets PowerShell find the module's dependencies (Spectre.Console, Terminal.Gui, Yoga, …) beside
/// <c>Strata.PowerShell.dll</c>. Import-Module loads <c>Strata.Dsl.dll</c> and
/// <c>Strata.Dsl.TerminalGui.dll</c> by path (the manifest's RequiredAssemblies), but the assemblies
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

        var candidate = Path.Combine(ModuleDirectory, name.Name + ".dll");
        return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
    }
}
