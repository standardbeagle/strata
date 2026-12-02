using System.Collections.ObjectModel;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using Microsoft.PowerShell;

namespace Strata.Dsl.Tests;

/// <summary>
/// Runs a script in a fresh in-process runspace with the Strata.PowerShell module imported.
/// </summary>
/// <remarks>
/// The runspace's execution policy is Bypass. A hosted SDK runspace on Windows otherwise takes the
/// machine policy (Restricted on a fresh box, including the GitHub windows runners), which refuses
/// to load Strata.PowerShell.psm1; the policy is runspace-scoped, so nothing outside the test changes.
/// A failed import throws here rather than letting the script run without the module, where
/// `Stack` resolves to whatever `stack.exe` is on PATH.
/// </remarks>
internal static class ModuleRunner
{
    private static readonly string ModulePath =
        Path.Combine(AppContext.BaseDirectory, "Strata.PowerShell.psd1");

    public static Collection<PSObject> Run(string script) => Run(script, out _);

    /// <summary>Run <paramref name="script"/> and collect what it wrote to the warning stream.</summary>
    public static Collection<PSObject> Run(string script, out IReadOnlyList<string> warnings)
    {
        var iss = InitialSessionState.CreateDefault();
        if (OperatingSystem.IsWindows())
        {
            iss.ExecutionPolicy = ExecutionPolicy.Bypass;
        }

        using var ps = PowerShell.Create(iss);
        ps.AddCommand("Import-Module").AddParameter("Name", ModulePath).AddParameter("Force").Invoke();
        ThrowOnErrors(ps, "Import-Module Strata.PowerShell failed");

        ps.Commands.Clear();
        var result = ps.AddScript(script).Invoke();
        ThrowOnErrors(ps, "PowerShell errors");
        warnings = ps.Streams.Warning.Select(w => w.Message).ToList();
        return result;
    }

    private static void ThrowOnErrors(PowerShell ps, string what)
    {
        if (ps.HadErrors)
        {
            var errors = string.Join("; ", ps.Streams.Error.Select(e => e.ToString()));
            throw new InvalidOperationException($"{what}: {errors}");
        }
    }
}
