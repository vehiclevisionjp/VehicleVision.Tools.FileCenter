# Vendored dependencies

## IPA-DN-Cores

- Location: `IPA-DN-Cores/`
- Upstream: https://github.com/IPA-CyberLab/IPA-DN-Cores
- Imported revision: `b7fb0d79471ffb9dd820d339226914ba6f3fd6b6`
- Imported on: 2026-10-06
- License: Apache-2.0; see `IPA-DN-Cores/LICENSE` and individual source headers.
- Import method: `git subtree add --prefix=vendor/IPA-DN-Cores --squash`.

All 760 tracked upstream files were imported, including shared projects, resources,
development utilities, and existing unit tests. Build outputs, local runtime data,
and the nested Git worktree metadata were excluded.

This directory is part of the FileCenter repository. Cores changes are committed
alongside FileCenter changes, without a separate repository or submodule update.
The subtree squash commit records the upstream revision in `git-subtree-split`.

To deliberately update the imported dependency from upstream:

```powershell
git subtree pull --prefix=vendor/IPA-DN-Cores https://github.com/IPA-CyberLab/IPA-DN-Cores.git <reviewed-commit-or-tag> --squash
```

Resolve any conflicts, update the imported revision above, and run
`scripts/dev.ps1 Verify` for Debug and Release before committing further changes.
