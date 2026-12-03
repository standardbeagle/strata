# Security policy

## Supported versions

Security fixes go into the latest release on NuGet (`StandardBeagle.Strata.*`) and the PowerShell
Gallery (`Strata.PowerShell`). Before 1.0 only the newest prerelease is supported; after 1.0, the
latest minor release of the current major version.

## Reporting a vulnerability

Please do **not** open a public issue for a security problem.

Report it privately through GitHub's private vulnerability reporting:
[Report a vulnerability](https://github.com/standardbeagle/strata/security/advisories/new)
(the **Security** tab of this repository, then **Report a vulnerability**).

Include what you can of:

- the affected package(s) and version(s);
- a description of the problem and its impact (for example a stylesheet, selector or JSONPath
  input that crashes or hangs the host, or reads data it should not);
- steps or a minimal input to reproduce it.

We aim to acknowledge a report within a week, and will keep you informed in the advisory while a
fix is prepared. Once a fixed release is out, the advisory is published with credit to the reporter
unless you ask otherwise.
