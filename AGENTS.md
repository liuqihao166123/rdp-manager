# Repository Guidelines

## Project Structure & Module Organization

This repository contains a Windows desktop RDP manager built with .NET 8 and WPF. The solution is `RemoteDesktopManager.sln`.

- `src/RemoteDesktopManager.Core`: domain models, validation, RDP file encoding, and service contracts.
- `src/RemoteDesktopManager.Infrastructure`: storage, credential, network status, RDP launch, and import/export services.
- `src/RemoteDesktopManager.App`: WPF UI, view models, converters, windows, manifest, and assets.
- `tests/RemoteDesktopManager.Tests`: xUnit tests covering core, infrastructure, and view model behavior.
- `scripts/build.ps1`: restore, test, and optional publish automation.
- `installer/`: Inno Setup installer scripts and localization assets.

## Build, Test, and Development Commands

Use PowerShell from the repository root.

- `.\scripts\build.ps1 -Configuration Debug`: restore packages and run tests in Debug.
- `.\scripts\build.ps1 -Configuration Release`: restore packages and run tests in Release.
- `.\scripts\build.ps1 -Configuration Release -Publish`: publish the app to `artifacts/publish/win-x64`.
- `dotnet test RemoteDesktopManager.sln --no-restore -c Debug`: run tests after a restore.

The build script prefers `.dotnet/dotnet.exe` when present and stores CLI, NuGet, and app data in workspace-local folders.

## Coding Style & Naming Conventions

Use C# with nullable reference types and implicit usings enabled. `Directory.Build.props` sets `LangVersion` to `latest`, deterministic builds, and `TreatWarningsAsErrors=true`; keep warning-free code. Follow existing four-space indentation and brace style. Name types and public members with `PascalCase`; use `Async` suffixes where applicable. Keep UI logic in view models and preserve the Core/Infrastructure/App separation.

## Testing Guidelines

Tests use xUnit with `Microsoft.NET.Test.Sdk` and `coverlet.collector`. Place tests in `tests/RemoteDesktopManager.Tests`, grouped by target type or feature, using names like `ProfileValidatorTests` and `MethodName_State_ExpectedResult` where helpful. Add tests for validation, serialization, credential handling, launch behavior, and view model state changes. Run `.\scripts\build.ps1 -Configuration Debug` before submitting.

## Commit & Pull Request Guidelines

Recent history uses conventional-style prefixes such as `feat:` and `chore:` followed by a concise summary. Continue that pattern, for example `feat: add profile import validation` or `chore: update installer metadata`.

Pull requests should include a short description, test results, linked issues when relevant, and screenshots or screen recordings for visible WPF UI changes. Call out installer, credential storage, or user data migration changes explicitly.

## Security & Configuration Tips

Do not store passwords in JSON, `.rdp` exports, logs, or command-line arguments. Credential behavior should remain scoped to the current Windows user through Windows Credential Manager. Treat `%LocalAppData%/RemoteDesktopManager` data as user-owned and avoid destructive migration or uninstall behavior without an explicit backup path.
