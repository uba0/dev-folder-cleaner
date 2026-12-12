# Dev Folder Cleaner

Made by **uba** · Discord `uba0.`

A small, portable Windows app for finding old `node_modules` folders and moving the ones you choose to the Recycle Bin.

**Local only. No account, telemetry, runtime downloads, or third-party packages.**

## Use it

1. Run `DevFolderCleaner.exe` from a release or your local `dist` folder.
2. On first launch the app looks for common project locations and imports your last workspace. Use **Find projects** to search again, **+ Add folder** to browse, or drag several folders into the window. You can also paste a path and press Enter. The app saves the list in `%LOCALAPPDATA%\DevFolderCleaner\folders.txt` and scans it when you open the app. **Scan all** refreshes the results. The × beside a location removes it from the list only.
3. Review dependency sizes, largest first. Filter by project or path; click the folder icon on a row to locate it in Explorer.
4. Select folders you no longer need and click **Move to Recycle Bin**. Review the paths before confirming.
5. To undo, open Windows Recycle Bin and restore the folders.

Close development servers and package installs before cleanup. To use a cleaned project again, reinstall its dependencies with its package manager, for example `npm ci` for a project with an npm lockfile.

Moving files to the Recycle Bin does **not** immediately free disk space. Empty it yourself after checking you no longer need the files. If Windows offers permanent deletion instead of recycling, cancel that prompt.

## Scope and safeguards

- Only folders named `node_modules` with a sibling `package.json` qualify.
- Source directories, manifests, and lockfiles outside those folders are not selected.
- Nothing is selected automatically. Filtering preserves previous selections; the confirmation includes selected paths even if hidden by the filter.
- Directory junctions and symbolic links are not traversed. A candidate containing links or unreadable files cannot be selected. This deliberately excludes many pnpm installations.
- Roots inside `node_modules`, roots reached through junctions, and candidates outside the scanned location are rejected.
- The app checks paths, manifests, and readability again before each operation.
- Cleanup uses the Windows shell's `IFileOperation` with `FOFX_RECYCLEONDELETE`, an undo record, and native permanent-deletion warnings enabled. There is no recursive permanent-delete fallback in the app.
- Cleanup is restricted to local fixed drives. The batch stops after the first failed or cancelled operation. Previous successful operations are not automatically rolled back; restore them through the Recycle Bin.
- Skipped folders and incomplete operations appear in **Scan notes**.

Sizes are logical file sizes, not guaranteed reclaimed disk space. Partially readable candidates can have incomplete totals and remain excluded. Folders are not locked against other processes: stop programs that modify dependencies before cleanup. Very long paths and filesystem permission restrictions may be reported as unavailable. Automatic age-based cleanup, caches, build folders, macOS, and Linux are outside v0.1's scope.

## Requirements

Windows 10 or 11, x64, with .NET Framework 4.8 or newer. No administrator privileges required. The executable is unsigned.

## Build and test

No SDK or NuGet restore is needed. The build uses the C# compiler included with .NET Framework.

```powershell
.\build.ps1 -Test
.\dist\DevFolderCleaner.exe
```

The scanner tests create isolated temporary projects and cover sizing, nested dependencies, excluded folders, cancellation, junction traversal, and cleanup validation. They never recycle real project folders.

Run `./build.ps1 -Test -Package` to also create portable and source ZIP archives plus SHA-256 checksums in `dist`. On systems whose script policy blocks local build scripts, you can invoke a reviewed script with a process-only override, for example `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test -Package`. This does not persistently change the system policy.

To exercise actual Windows recycling and restoration on a generated fixture:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File .\tests\RecycleIntegration.ps1
```

The integration test may show Windows shell dialogs depending on your settings. It verifies the fixture appears in the Recycle Bin and restores its exact content. It does not empty the Recycle Bin.

## Project layout

```text
src/Scanner.cs               Scan, measure, validate paths
src/RecycleBin.cs            Windows shell recycling
src/Program.cs               Desktop UI and background work
tests/ScannerTests.cs        Isolated scanner tests
tests/RecycleIntegration.ps1 Actual recycle-and-restore test
build.ps1                   Build and optional tests
```

## Publish on GitHub

Upload this folder as its own repository. The included GitHub Actions workflow builds the app and runs scanner tests on Windows for pushes and pull requests. Download its `DevFolderCleaner-windows` artifact, or attach your local executable, README, and LICENSE to a GitHub Release. Keep generated binaries in releases; `dist/` is excluded from Git.

## Contributing

Small, focused fixes are welcome. Explain the issue, include reproduction steps, and run `build.ps1 -Test`. Changes to deletion or path handling should include safety tests. Do not attach private paths, tokens, or real dependency contents to issues.

## License

[MIT](LICENSE).
