# Execution Obligation Ledger — M0035

**Milestone:** docs/milestones/M0035-unified-workbench-nuget-release.md
**Updated:** 2026-11-29 (planning amendment A1)

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| VER-01 | One authoritative workbench version; all registered packages use the same effective SemVer, with no tool-local release-version literals. | pending | |
| VER-02 | Prerelease by default in both repository packaging and the official pipeline; stable preparation and publication each require explicit -Stable. | pending | |
| VER-03 | Every installed CLI reports the complete effective package version including prerelease suffix; Hygiene update discovery handles prerelease safely without downgrade or implicit channel switching. | pending | |
| REG-01 | One explicit extensible tool registry and shared build/pack/qualification orchestration covering all three tools and shared source; no tool-specific branching in common release mechanics. | pending | |
| QUAL-01 | Release qualification invokes each exact packaged CLI in isolation, validates version/help/embedded skill and focused tool-specific consumer behavior. | pending | |
| ART-01 | A complete immutable candidate inventory binds all packages, effective version, clean source revision and hashes; stale, incomplete, mixed or changed artifacts are rejected. | pending | |
| PUB-01 | Explicit publication of the exact qualified complete candidate to a single selected NuGet feed, with safe credential handling, prerelease/stable guard and truthful failure reporting. | pending | |
| PUB-02 | Partial publication can resume against the same candidate and target without rebuilding or silently accepting conflicting package identities. | pending | |
| REL-01 | One coordinated release identity/tag and GitHub release per workbench version; documented finalization only after complete feed publication, without implicit remote mutations. | pending | |
| VAL-01 | Reconcile live validation entrypoints, receipts and current-version assertions with the unified pipeline, preserving material release checks and separating ordinary development feedback from installed qualification. | pending | |
| TEST-01 | Focused executable release-infrastructure checks, actual local pack/install of all three tools, local push and controlled failure/resume checks; no live public publication. | pending | |
| DOC-01 | Update operative engineering, architecture and user documentation to explain version authority, prerelease/stable commands, qualification, publication and recovery. | pending | |

| TEST-02 | Reconcile the three inherited Hygiene CLI failures and directly equivalent qualification fixtures with current product authority, preserve meaningful regression coverage and record focused outcomes. | pending | Added by A1 (2026-11-29). |

## Amendments

| Amendment | Change |
|---|---|
| A1 (2026-11-29) | Added TEST-02; narrowly authorized inherited test/fixture corrections and demonstrated current-contract product repairs. Original obligations remain unchanged. |

## Completion accounting

The milestone is authoritative. Preserve all IDs; record truthful dispositions and results. Effective obligations must all be done for COMPLETE; otherwise report BLOCKED. Only a planning amendment may change obligations; preserve superseded rows and replacements. Focused validation evidence is separate from this inventory.
