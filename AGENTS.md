# HLU Tool ArcGIS Pro instructions

This repository owns the existing C#/.NET ArcGIS Pro application. Default branch: `master`, not `main`; verify the current branch, HEAD, working tree and concurrent work before editing.

## Independent maintenance

Ordinary ArcGIS Pro maintenance may proceed under Andy's explicit task authorisation without a QGIS migration task ID or migration architecture approval. Do not turn maintenance into migration refactoring or change shared interfaces incidentally. Preserve existing functionality, comments, XML documentation and implementation explanations; follow [HLUTool/.editorconfig](HLUTool/.editorconfig).

Use the source and both ArcGIS guides together; report inconsistencies rather than silently selecting an interpretation. Keep changes focused, document substantive new logic, and use British English in documentation/user-facing text while preserving identifiers. Never store credentials, confidential client data or sensitive habitat data.

Follow the shared [version control and publication rules](../HLUTool-QGIS-Project/AGENTS.md#version-control-and-publication): local commits are permitted within an authorised task's scope unless Andy instructs otherwise, while push, merge, publication and release each need his explicit permission, which may be granted for a specific task or branch and may explicitly cover several actions. A commit or push is not evidence of completion or approval. Keep independent maintenance working even if the migration project checkout is unavailable.

## Migration work

For QGIS-migration tasks, follow [HLUTool-QGIS-Project/AGENTS.md](../HLUTool-QGIS-Project/AGENTS.md), the authoritative shared instructions, requirements and decisions. Consult the latest approved decisions before dependent work and use its task-summary architectural handoff. If the sibling checkout is unavailable, obtain a verified revision from `HabitatFramework/HLUTool-QGIS-Project`; report missing dependencies rather than inventing them.

## Build and validation

The project uses Windows, WPF and ArcGIS Pro SDK targets; a generic .NET environment is not sufficient evidence of GIS behaviour. From this repository root, `dotnet build .\HLUTool\HLUTool.sln --configuration Debug` is a source-derived candidate baseline, not a verified command. P03 must establish the migration baseline; independent maintenance should record its own relevant baseline and checks.

No automated test project was found in the 7 December 2026 inventory. Recheck available tests and use the relevant licensed ArcGIS environment for affected workflows; distinguish source inspection, compilation and runtime tests and report checks not performed. Do not add connection files or connection strings containing saved credentials.
