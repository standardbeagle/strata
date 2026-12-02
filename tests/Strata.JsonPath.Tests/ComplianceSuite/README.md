# JSONPath Compliance Test Suite (RFC 9535)

`cts.json` is the generated suite file of the
[jsonpath-compliance-test-suite](https://github.com/jsonpath-standard/jsonpath-compliance-test-suite),
copied unmodified.

- Source: `https://raw.githubusercontent.com/jsonpath-standard/jsonpath-compliance-test-suite/e066b042b4ac29fc2677179781b5c07d9aa13da9/cts.json`
- Commit: `e066b042b4ac29fc2677179781b5c07d9aa13da9` (2026-12-01)
- SHA-256 of `cts.json`: `571c354003b1f7ab27c2b4355106eed47d26199ff3df33416e5f7613d8ba835e`
- Copyright 2020 VMware, Inc. Licensed under the BSD-2 license; see `LICENSE` and `NOTICE`
  (copied unmodified from the same commit).

`RfcComplianceSuiteTests` runs every case through `JsonPathSelectorLanguage`. Cases Strata is known
to fail are listed there with the reason; a listed case that starts passing fails the test, so the
list has to be kept current. To update the suite, replace these three files from a newer commit and
update the commit and hash above.
